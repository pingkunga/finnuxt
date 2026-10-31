using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PortfolioTracker.Application.Common.Interfaces;
using PortfolioTracker.Application.Features.MarketPrices;
using PortfolioTracker.Application.Features.Transactions;
using PortfolioTracker.Domain.Entities;
using PortfolioTracker.Infrastructure.Services;
using Xunit;

namespace PortfolioTracker.Application.Tests;

public class YahooParseTests
{
    // 2025-01-02 03:00Z, 2025-01-03 03:00Z (null close), 2025-01-04 20:00Z (= 2025-01-05 in Bangkok)
    private const string Json = """
    {"chart":{"result":[{
      "meta":{"exchangeTimezoneName":"Asia/Bangkok"},
      "timestamp":[1735786800,1735873200,1736020800],
      "indicators":{
        "quote":[{"close":[35.25,null,36.5]}],
        "adjclose":[{"adjclose":[34.1,null,35.2]}]}
    }],"error":null}}
    """;

    [Fact]
    public void Skips_null_closes_and_uses_exchange_timezone_for_dates()
    {
        var pts = YahooPriceFetcher.Parse(Json);
        Assert.Equal(2, pts.Count);
        Assert.Equal(new PricePoint(new DateOnly(2025, 1, 2), 35.25m, 34.1m), pts[0]);
        Assert.Equal(new DateOnly(2025, 1, 5), pts[1].Date);
        Assert.Equal(36.5m, pts[1].Close);
    }

    [Fact]
    public void Missing_timestamps_returns_empty()
    {
        Assert.Empty(YahooPriceFetcher.Parse("""{"chart":{"result":[{"meta":{}}],"error":null}}"""));
    }

    [Fact]
    public void Yahoo_error_throws()
    {
        Assert.ThrowsAny<Exception>(() => YahooPriceFetcher.Parse(
            """{"chart":{"result":null,"error":{"code":"Not Found","description":"No data found"}}}"""));
    }
}

public class SyncPricesHandlerTests
{
    private sealed class FakeFetcher : IPriceHistoryFetcher
    {
        public List<(string Symbol, DateOnly From, DateOnly To)> Calls { get; } = [];
        public HashSet<string> Failing { get; } = [];

        public Task<IReadOnlyList<PricePoint>> FetchAsync(string symbol, DateOnly from, DateOnly to, CancellationToken ct)
        {
            Calls.Add((symbol, from, to));
            if (Failing.Contains(symbol)) throw new HttpRequestException("boom");
            IReadOnlyList<PricePoint> pts =
            [
                new(to.AddDays(-1), 10m, null),
                new(to, 11m, null)
            ];
            return Task.FromResult(pts);
        }
    }

    private static readonly DateTimeOffset T0 = new(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);

    private static (SyncPricesHandler h, TestDb db, FakeFetcher f, FakeClock c) Build()
    {
        var db = TestDb.Create();
        var f = new FakeFetcher();
        var c = new FakeClock(T0);
        return (new SyncPricesHandler(db, f, c, NullLogger<SyncPricesHandler>.Instance), db, f, c);
    }

    private static Asset NewAsset(string? ticker) => new()
    {
        Id = Guid.NewGuid(), PortfolioId = Guid.NewGuid(), UserId = Guid.NewGuid(),
        Name = Guid.NewGuid().ToString("N"), Ticker = ticker
    };

    [Fact]
    public async Task First_sync_fetches_five_years_for_normalized_symbol()
    {
        var (h, db, f, _) = Build();
        var a = NewAsset("ptt.bk");
        db.Assets.Add(a);
        await db.SaveChangesAsync();

        var res = await h.Handle(new SyncPricesRequest([a.Id]), default);

        var call = Assert.Single(f.Calls);
        Assert.Equal("PTT.BK", call.Symbol);
        Assert.Equal(new DateOnly(2021, 11, 2), call.From);
        Assert.Equal(new DateOnly(2026, 11, 2), call.To);
        Assert.Equal(new SyncPricesResult("PTT.BK", 2, null), Assert.Single(res));
        Assert.Equal(2, await db.PriceHistory.CountAsync());
    }

    [Fact]
    public async Task Skips_when_fetched_within_six_hours()
    {
        var (h, db, f, c) = Build();
        var a = NewAsset("PTT.BK");
        db.Assets.Add(a);
        await db.SaveChangesAsync();
        await h.Handle(new SyncPricesRequest([a.Id]), default);

        c.Now = T0.AddHours(5);
        await h.Handle(new SyncPricesRequest([a.Id]), default);

        Assert.Single(f.Calls);
    }

    [Fact]
    public async Task Later_sync_tops_up_from_three_days_before_latest_without_duplicates()
    {
        var (h, db, f, c) = Build();
        var a = NewAsset("PTT.BK");
        db.Assets.Add(a);
        await db.SaveChangesAsync();
        await h.Handle(new SyncPricesRequest([a.Id]), default); // stores 2026-11-01 and 2026-11-02

        c.Now = T0.AddDays(2); // 2026-11-04
        var res = await h.Handle(new SyncPricesRequest([a.Id]), default);

        Assert.Equal(2, f.Calls.Count);
        Assert.Equal(new DateOnly(2026, 10, 30), f.Calls[1].From); // latest 11-02 minus 3 days
        Assert.Equal(2, Assert.Single(res).Added); // 11-03 and 11-04 are new
        Assert.Equal(4, await db.PriceHistory.CountAsync());
    }

    [Fact]
    public async Task One_failing_symbol_does_not_fail_the_others()
    {
        var (h, db, f, _) = Build();
        f.Failing.Add("BAD.BK");
        var bad = NewAsset("BAD.BK");
        var good = NewAsset("PTT.BK");
        db.Assets.AddRange(bad, good);
        await db.SaveChangesAsync();

        var res = await h.Handle(new SyncPricesRequest([bad.Id, good.Id]), default);

        Assert.NotNull(res.Single(r => r.Symbol == "BAD.BK").Error);
        Assert.Null(res.Single(r => r.Symbol == "PTT.BK").Error);
        Assert.Equal(2, await db.PriceHistory.CountAsync(p => p.Symbol == "PTT.BK"));
    }

    [Fact]
    public async Task Assets_without_ticker_or_not_requested_are_ignored()
    {
        var (h, db, f, _) = Build();
        var none = NewAsset(null);
        var other = NewAsset("AOT.BK");
        db.Assets.AddRange(none, other);
        await db.SaveChangesAsync();

        var res = await h.Handle(new SyncPricesRequest([none.Id]), default);

        Assert.Empty(res);
        Assert.Empty(f.Calls);
    }
}

public class HistoryMarketPriceTests
{
    [Fact]
    public async Task Uses_last_close_on_or_before_entry_date_within_seven_days()
    {
        var db = TestDb.Create();
        var asset = new Asset { Id = Guid.NewGuid(), PortfolioId = Guid.NewGuid(), UserId = Guid.NewGuid(), Name = "PTT", Ticker = "ptt.bk" };
        db.Assets.Add(asset);
        var sat = new DateOnly(2026, 10, 31); // Saturday: no trading, expect Friday's close
        var old = new DateOnly(2026, 9, 1);   // no price within 7 days before it
        foreach (var d in new[] { sat, old })
            db.Transactions.Add(new Transaction
            {
                Id = Guid.NewGuid(), PortfolioId = asset.PortfolioId, UserId = asset.UserId, AssetId = asset.Id,
                TxnDate = d, Type = TransactionType.Adjust, Amount = 1000m
            });
        db.PriceHistory.AddRange(
            new PriceHistory { Symbol = "PTT.BK", PriceDate = new DateOnly(2026, 10, 30), Close = 33.5m },
            new PriceHistory { Symbol = "PTT.BK", PriceDate = new DateOnly(2026, 10, 29), Close = 33m },
            new PriceHistory { Symbol = "OTHER.BK", PriceDate = new DateOnly(2026, 9, 1), Close = 99m });
        await db.SaveChangesAsync();

        var list = await new GetAssetHistoryHandler(db).Handle(asset.Id, default);

        Assert.Equal(33.5m, list.Single(e => e.Date == sat).MarketPrice);
        Assert.Null(list.Single(e => e.Date == old).MarketPrice);
    }
}
