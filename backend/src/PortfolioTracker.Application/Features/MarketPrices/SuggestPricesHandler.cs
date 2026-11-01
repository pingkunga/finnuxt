using Microsoft.EntityFrameworkCore;
using PortfolioTracker.Application.Common;
using PortfolioTracker.Application.Common.Interfaces;

namespace PortfolioTracker.Application.Features.MarketPrices;

public record SuggestedPrice(Guid AssetId, string Symbol, decimal Price, DateOnly PriceDate);

// Market close to offer in the Update grid's Price cell for an entry date. Read-only: the user
// decides whether to use it. Symbols come only from the caller's own (filtered) assets.
public class SuggestPricesHandler(IApplicationDbContext db)
{
    public async Task<List<SuggestedPrice>> Handle(DateOnly date, CancellationToken ct)
    {
        var assets = await db.Assets.Where(a => a.IsActive && a.Ticker != null && a.Ticker != "")
            .Select(a => new { a.Id, a.Ticker }).ToListAsync(ct);
        if (assets.Count == 0) return [];

        var symbols = assets.Select(a => a.Ticker!.Trim().ToUpperInvariant()).Distinct().ToList();
        var lo = date.AddDays(-PriceLookup.MaxLookbackDays);
        var prices = (await db.PriceHistory
                .Where(p => symbols.Contains(p.Symbol) && p.Currency == PriceLookup.Currency && p.PriceDate >= lo && p.PriceDate <= date)
                .ToListAsync(ct))
            .GroupBy(p => p.Symbol).ToDictionary(g => g.Key, g => g.OrderBy(p => p.PriceDate).ToList());

        var result = new List<SuggestedPrice>();
        foreach (var a in assets)
        {
            var symbol = a.Ticker!.Trim().ToUpperInvariant();
            if (!prices.TryGetValue(symbol, out var list)) continue;
            var hit = list.LastOrDefault(p => p.PriceDate <= date);
            if (hit is not null) result.Add(new SuggestedPrice(a.Id, symbol, hit.Close, hit.PriceDate));
        }
        return result;
    }
}
