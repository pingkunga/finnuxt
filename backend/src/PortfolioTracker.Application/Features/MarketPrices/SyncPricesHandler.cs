using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PortfolioTracker.Application.Common.Interfaces;
using PortfolioTracker.Domain.Entities;

namespace PortfolioTracker.Application.Features.MarketPrices;

public record SyncPricesRequest(List<Guid>? AssetIds);
public record SyncPricesResult(string Symbol, int Added, string? Error);

// Pulls daily prices for the tickers of the caller's own assets into price_history.
// Best effort: one failing symbol never fails the others.
public class SyncPricesHandler(IApplicationDbContext db, IPriceHistoryFetcher fetcher, TimeProvider clock,
    ILogger<SyncPricesHandler> logger)
{
    private static readonly TimeSpan FreshFor = TimeSpan.FromHours(6);

    public async Task<List<SyncPricesResult>> Handle(SyncPricesRequest r, CancellationToken ct)
    {
        var ids = r.AssetIds?.Distinct().ToList() ?? [];
        if (ids.Count == 0) return [];

        // db.Assets is user-filtered, so another user's asset ids yield nothing.
        var symbols = (await db.Assets.Where(a => ids.Contains(a.Id) && a.Ticker != null && a.Ticker != "")
                .Select(a => a.Ticker!).ToListAsync(ct))
            .Select(t => t.Trim().ToUpperInvariant()).Distinct().ToList();

        var results = new List<SyncPricesResult>();
        foreach (var symbol in symbols)
        {
            try
            {
                results.Add(new SyncPricesResult(symbol, await SyncOne(symbol, ct), null));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Price sync failed for {Symbol}", symbol);
                results.Add(new SyncPricesResult(symbol, 0, "ดึงราคาไม่สำเร็จ"));
            }
        }
        return results;
    }

    private async Task<int> SyncOne(string symbol, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);

        var rows = db.PriceHistory.Where(p => p.Symbol == symbol);
        var lastFetched = await rows.MaxAsync(p => (DateTimeOffset?)p.FetchedAt, ct);
        if (lastFetched is not null && now - lastFetched < FreshFor) return 0;

        var latest = await rows.MaxAsync(p => (DateOnly?)p.PriceDate, ct);
        // First time: 5 years. Later: top up from a few days before the newest stored day.
        var from = latest is null ? today.AddYears(-5) : latest.Value.AddDays(-3);

        var points = await fetcher.FetchAsync(symbol, from, today, ct);
        var existing = await rows.Where(p => p.PriceDate >= from).ToDictionaryAsync(p => p.PriceDate, ct);

        var added = 0;
        foreach (var pt in points)
        {
            if (existing.TryGetValue(pt.Date, out var row))
            {
                row.Close = pt.Close;
                row.AdjClose = pt.AdjClose;
                row.Currency = pt.Currency;
                row.FetchedAt = now;
            }
            else
            {
                db.PriceHistory.Add(new PriceHistory
                {
                    Symbol = symbol, PriceDate = pt.Date, Close = pt.Close, AdjClose = pt.AdjClose, Currency = pt.Currency, FetchedAt = now
                });
                added++;
            }
        }
        await db.SaveChangesAsync(ct);
        return added;
    }
}
