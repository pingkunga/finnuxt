using Microsoft.EntityFrameworkCore;
using PortfolioTracker.Application.Common.Interfaces;
using PortfolioTracker.Domain.Entities;

namespace PortfolioTracker.Application.Features.Dashboard;

public record SummaryResponse(
    decimal NetWorth, DateOnly? AsOf, decimal? ChangeAmount, decimal? ChangePct,
    decimal? UnrealizedGain, decimal? ProjectedAnnualIncome, int StaleAssets, int AssetCount);
public record AllocationSlice(string Category, decimal Value, decimal Pct);
public record CategoryAmount(string Category, decimal Value);
public record PortfolioSlice(Guid PortfolioId, string Name, decimal Total, decimal Pct, List<CategoryAmount> Categories);
public record HistoryPoint(DateOnly Date, decimal NetWorth);
public record Mover(Guid AssetId, string Name, decimal Change, decimal? ChangePct);

// Net worth at a date = sum of each active asset's latest position on or before that date (carry-forward).
internal static class NetWorthMath
{
    public static decimal At(Dictionary<Guid, List<Position>> byAsset, DateOnly date) =>
        byAsset.Values.Sum(list => list.LastOrDefault(p => p.AsOfDate <= date)?.MarketValue ?? 0m);

    public static async Task<Dictionary<Guid, List<Position>>> Load(IApplicationDbContext db, IEnumerable<Guid> assetIds, CancellationToken ct)
    {
        var ids = assetIds.ToList();
        var all = await db.Positions.Where(p => ids.Contains(p.AssetId)).OrderBy(p => p.AsOfDate).ToListAsync(ct);
        return all.GroupBy(p => p.AssetId).ToDictionary(g => g.Key, g => g.ToList());
    }
}

public class GetSummaryHandler(IApplicationDbContext db)
{
    public async Task<SummaryResponse> Handle(CancellationToken ct)
    {
        var assets = await db.Assets.Where(a => a.IsActive).ToListAsync(ct);
        var byAsset = await NetWorthMath.Load(db, assets.Select(a => a.Id), ct);
        var dates = byAsset.Values.SelectMany(l => l).Select(p => p.AsOfDate).Distinct().OrderBy(d => d).ToList();
        if (dates.Count == 0) return new SummaryResponse(0, null, null, null, null, null, 0, assets.Count);

        var asOf = dates[^1];
        var net = NetWorthMath.At(byAsset, asOf);

        // Compare with ~1 month earlier when history exists, else the previous recorded date.
        var target = asOf.AddMonths(-1);
        var prevDate = dates.LastOrDefault(d => d <= target);
        if (prevDate == default && dates.Count > 1) prevDate = dates[^2];
        decimal? change = null, pct = null;
        if (prevDate != default)
        {
            var prev = NetWorthMath.At(byAsset, prevDate);
            change = net - prev;
            pct = prev == 0 ? null : Math.Round(change.Value / prev * 100, 2);
        }

        decimal unrealized = 0; var anyCost = false; decimal income = 0; var stale = 0;
        var today = DateOnly.FromDateTime(DateTime.Today);
        foreach (var a in assets)
        {
            var last = byAsset.GetValueOrDefault(a.Id)?.LastOrDefault();
            if (last is null) { stale++; continue; }
            if (today.DayNumber - last.AsOfDate.DayNumber > 45) stale++;
            if (last.Quantity.HasValue && last.AverageCost.HasValue)
            { unrealized += last.MarketValue - last.Quantity.Value * last.AverageCost.Value; anyCost = true; }
            if (a.YieldRatePct.HasValue) income += last.MarketValue * a.YieldRatePct.Value / 100m;
        }
        return new SummaryResponse(net, asOf, change, pct, anyCost ? unrealized : null,
            income > 0 ? Math.Round(income, 2) : null, stale, assets.Count);
    }
}

public class GetAllocationHandler(IApplicationDbContext db)
{
    public async Task<List<AllocationSlice>> Handle(CancellationToken ct)
    {
        var assets = await db.Assets.Where(a => a.IsActive).ToListAsync(ct);
        var byAsset = await NetWorthMath.Load(db, assets.Select(a => a.Id), ct);
        var rows = assets
            .Select(a => new { a.Category, Value = byAsset.GetValueOrDefault(a.Id)?.LastOrDefault()?.MarketValue ?? 0m })
            .GroupBy(x => x.Category)
            .Select(g => new { Category = g.Key.ToString(), Value = g.Sum(x => x.Value) })
            .Where(x => x.Value > 0).OrderByDescending(x => x.Value).ToList();
        var total = rows.Sum(x => x.Value);
        return rows.Select(x => new AllocationSlice(x.Category, x.Value, total == 0 ? 0 : Math.Round(x.Value / total * 100, 2))).ToList();
    }
}

// Same "latest position per active asset" rule as allocation, grouped by account then category,
// so the account totals add up to Net Worth.
public class GetByPortfolioHandler(IApplicationDbContext db)
{
    public async Task<List<PortfolioSlice>> Handle(CancellationToken ct)
    {
        var assets = await db.Assets.Where(a => a.IsActive).ToListAsync(ct);
        var names = await db.Portfolios.ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var byAsset = await NetWorthMath.Load(db, assets.Select(a => a.Id), ct);

        var groups = assets
            .Select(a => new { a.PortfolioId, a.Category, Value = byAsset.GetValueOrDefault(a.Id)?.LastOrDefault()?.MarketValue ?? 0m })
            .Where(x => x.Value > 0)
            .GroupBy(x => x.PortfolioId)
            .Select(g => new
            {
                PortfolioId = g.Key,
                Total = g.Sum(x => x.Value),
                Categories = g.GroupBy(x => x.Category)
                    .Select(c => new CategoryAmount(c.Key.ToString(), c.Sum(x => x.Value)))
                    .OrderByDescending(c => c.Value).ToList()
            })
            .OrderByDescending(x => x.Total).ToList();

        var grand = groups.Sum(x => x.Total);
        return groups.Select(x => new PortfolioSlice(
            x.PortfolioId, names.GetValueOrDefault(x.PortfolioId) ?? "", x.Total,
            grand == 0 ? 0 : Math.Round(x.Total / grand * 100, 2), x.Categories)).ToList();
    }
}

public class GetHistoryHandler(IApplicationDbContext db)
{
    public async Task<List<HistoryPoint>> Handle(CancellationToken ct)
    {
        var assets = await db.Assets.Where(a => a.IsActive).Select(a => a.Id).ToListAsync(ct);
        var byAsset = await NetWorthMath.Load(db, assets, ct);
        return byAsset.Values.SelectMany(l => l).Select(p => p.AsOfDate).Distinct().OrderBy(d => d)
            .Select(d => new HistoryPoint(d, NetWorthMath.At(byAsset, d))).ToList();
    }
}

public class GetTopMoversHandler(IApplicationDbContext db)
{
    public async Task<List<Mover>> Handle(CancellationToken ct)
    {
        var assets = await db.Assets.Where(a => a.IsActive).ToListAsync(ct);
        var byAsset = await NetWorthMath.Load(db, assets.Select(a => a.Id), ct);
        var movers = new List<Mover>();
        foreach (var a in assets)
        {
            var list = byAsset.GetValueOrDefault(a.Id);
            if (list is null || list.Count < 2) continue;
            var change = list[^1].MarketValue - list[^2].MarketValue;
            if (change == 0) continue;
            var prev = list[^2].MarketValue;
            movers.Add(new Mover(a.Id, a.Name, change, prev == 0 ? null : Math.Round(change / prev * 100, 2)));
        }
        return movers.OrderByDescending(m => Math.Abs(m.Change)).Take(5).ToList();
    }
}
