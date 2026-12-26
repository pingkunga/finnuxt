using PortfolioTracker.Application.Common.Exceptions;
using PortfolioTracker.Application.Features.Risk;
using PortfolioTracker.Domain.Entities;
using Xunit;

namespace PortfolioTracker.Application.Tests;

public class RiskHandlerTests
{
    static readonly Guid UserId = Guid.NewGuid();
    static readonly DateOnly Start = new(2024, 1, 1);

    static GetRiskHandler Handler(TestDb db, string? limit = null) =>
        new(db, [new PlainRiskEngine()], new RiskOptions { MaxPriceDate = limit });

    // Seeds stock assets (ticker, market value) and `days` weekday prices per ticker; firstDay lets a ticker start late.
    static TestDb Seed((string Ticker, decimal Value)[] holdings, int days = 120, Dictionary<string, int>? firstDay = null)
    {
        var db = TestDb.Create();
        var pf = new Portfolio { Id = Guid.NewGuid(), UserId = UserId, Name = "P", Type = PortfolioType.Broker };
        db.Portfolios.Add(pf);
        var dates = Enumerable.Range(0, days * 2).Select(i => Start.AddDays(i)).Where(d => d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)).Take(days).ToList();
        var k = 0;
        var seeded = new HashSet<string>();
        foreach (var (ticker, value) in holdings)
        {
            var asset = new Asset { Id = Guid.NewGuid(), PortfolioId = pf.Id, UserId = UserId, Name = $"{ticker}-{k}", Ticker = ticker, Category = AssetCategory.StockPort, Unit = AssetUnit.Share };
            db.Assets.Add(asset);
            db.Positions.Add(new Position { Id = Guid.NewGuid(), AssetId = asset.Id, UserId = UserId, AsOfDate = dates[^1], Quantity = 1, Price = value, MarketValue = value });
            if (!seeded.Add(ticker)) { k++; continue; }
            var rnd = new Random(ticker.GetHashCode() ^ 7);
            double px = 10 + k;
            for (var i = 0; i < dates.Count; i++)
            {
                px *= 1 + (rnd.NextDouble() - 0.5) * 0.04;
                if (i < (firstDay?.GetValueOrDefault(ticker) ?? 0)) continue;
                db.PriceHistory.Add(new PriceHistory { Symbol = ticker, PriceDate = dates[i], Close = (decimal)px, AdjClose = (decimal)px, Currency = "THB" });
            }
            k++;
        }
        db.SaveChanges();
        return db;
    }

    [Fact]
    public async Task Selected_tickers_narrow_the_analysis_and_renormalise_weights()
    {
        using var db = Seed([("AAA.BK", 600m), ("BBB.BK", 300m), ("CCC.BK", 100m)]);
        var r = await Handler(db).Handle(new RiskQuery(null, null, null, null, ["bbb.bk", "CCC.BK"]), default);
        Assert.Equal(["BBB.BK", "CCC.BK"], r.Assets.Select(a => a.Ticker));
        Assert.Equal([75.0, 25.0], r.Assets.Select(a => a.WeightPct));
        Assert.Equal(["AAA.BK", "BBB.BK", "CCC.BK"], r.Universe);   // picker still lists every holding
        await Assert.ThrowsAsync<ValidationException>(() => Handler(db).Handle(new RiskQuery(null, null, null, null, ["ZZZ.BK"]), default));
    }

    [Fact]
    public async Task Caller_cutoff_overrides_the_server_default_and_caps_the_window()
    {
        using var db = Seed([("AAA.BK", 600m), ("BBB.BK", 400m)]);
        var cut = Start.AddDays(60);
        var byCaller = await Handler(db, "2099-01-01").Handle(new RiskQuery(Start, null, null, null, null, cut), default);
        Assert.True(byCaller.To <= cut);
        Assert.Equal(cut, byCaller.DataLimit);
        var byDefault = await Handler(db, cut.ToString("yyyy-MM-dd")).Handle(new RiskQuery(Start, null, null, null), default);
        Assert.True(byDefault.To <= cut);
        Assert.Equal(cut, byDefault.DefaultCutoff);
    }

    sealed class DownEngine : IRiskEngine
    {
        public string Name => "python";
        public Task<EngineResult> Compute(double[,] returns, double[] weights, double alpha, CancellationToken ct) =>
            throw new EngineUnavailableException("down");
    }

    [Fact]
    public async Task Pairs_cover_every_two_available_engines_and_skip_a_down_one()
    {
        using var db = Seed([("AAA.BK", 600m), ("BBB.BK", 400m), ("CCC.BK", 300m)]);
        var both = new GetRiskHandler(db, [new PlainRiskEngine(), new PlainRiskEngine2()], new RiskOptions());
        var r = await both.Handle(new RiskQuery(null, null, null, null), default);
        var pair = Assert.Single(r.Pairs);
        Assert.Equal(("plain", "plain2"), (pair.A, pair.B));
        Assert.True(pair.MaxAbsDiffRiskContributionPct < 1e-9);

        var withDown = new GetRiskHandler(db, [new PlainRiskEngine(), new DownEngine()], new RiskOptions());
        var r2 = await withDown.Handle(new RiskQuery(null, null, null, null), default);
        Assert.Empty(r2.Pairs);
        Assert.False(r2.Engines.Single(e => e.Name == "python").Available);
    }

    // A second engine with a different name but the same maths, to exercise pairing without the Python/MathNet projects.
    sealed class PlainRiskEngine2 : IRiskEngine
    {
        readonly PlainRiskEngine inner = new();
        public string Name => "plain2";
        public Task<EngineResult> Compute(double[,] returns, double[] weights, double alpha, CancellationToken ct) =>
            inner.Compute(returns, weights, alpha, ct);
    }

    [Fact]
    public async Task Weights_are_market_value_share_and_contributions_sum_to_100()
    {
        using var db = Seed([("AAA.BK", 600m), ("BBB.BK", 300m), ("CCC.BK", 100m)]);
        var r = await Handler(db).Handle(new RiskQuery(null, null, null, null), default);
        Assert.Equal(119, r.Days);
        Assert.Equal(["AAA.BK", "BBB.BK", "CCC.BK"], r.Assets.Select(a => a.Ticker));
        Assert.Equal([60.0, 30.0, 10.0], r.Assets.Select(a => a.WeightPct));
        Assert.Equal(100.0, r.Assets.Sum(a => a.RiskContributionPct), 2);
        Assert.Equal(100.0, r.Assets.Sum(a => a.EqualWeightRiskContributionPct), 2);
        Assert.Equal(100.0, r.Assets.Sum(a => a.ErcWeightPct), 2);
        Assert.True(r.Holdings!.EffectiveBets is > 1 and <= 3);
        Assert.True(r.Holdings.EsPct >= r.Holdings.VarPct);
    }

    [Fact]
    public async Task Same_ticker_in_two_assets_is_summed()
    {
        using var db = Seed([("AAA.BK", 100m), ("AAA.BK", 100m), ("BBB.BK", 200m)]);
        var r = await Handler(db).Handle(new RiskQuery(null, null, null, null), default);
        Assert.Equal(2, r.Assets.Count);
        Assert.Equal(50.0, r.Assets.First(a => a.Ticker == "AAA.BK").WeightPct);
    }

    [Fact]
    public async Task Short_history_asset_is_excluded_and_weights_renormalised()
    {
        using var db = Seed([("AAA.BK", 500m), ("BBB.BK", 300m), ("NEW.BK", 200m)], firstDay: new() { ["NEW.BK"] = 60 });
        var r = await Handler(db).Handle(new RiskQuery(null, null, null, null), default);
        Assert.Equal(["NEW.BK"], r.Excluded.Select(e => e.Ticker));
        Assert.Equal(2, r.Assets.Count);
        Assert.Equal(100.0, r.Assets.Sum(a => a.WeightPct), 3);
        Assert.Equal(62.5, r.Assets.First(a => a.Ticker == "AAA.BK").WeightPct, 3);
    }

    [Fact]
    public async Task Max_price_date_caps_the_window_even_when_to_is_later()
    {
        using var db = Seed([("AAA.BK", 100m), ("BBB.BK", 100m)], days: 200);
        var cap = Start.AddDays(100);
        var r = await Handler(db, cap.ToString("yyyy-MM-dd")).Handle(new RiskQuery(null, Start.AddDays(400), null, null), default);
        Assert.True(r.To <= cap);
        Assert.Equal(cap, r.DataLimit);
    }

    [Fact]
    public async Task Unknown_engine_is_rejected_and_fewer_than_two_holdings_returns_empty()
    {
        using var db = Seed([("AAA.BK", 100m), ("BBB.BK", 100m)]);
        await Assert.ThrowsAsync<ValidationException>(() => Handler(db).Handle(new RiskQuery(null, null, null, "nope"), default));
        using var one = Seed([("AAA.BK", 100m)]);
        var r = await Handler(one).Handle(new RiskQuery(null, null, null, null), default);
        Assert.Equal(0, r.Days);
        Assert.Empty(r.Assets);
    }
}
