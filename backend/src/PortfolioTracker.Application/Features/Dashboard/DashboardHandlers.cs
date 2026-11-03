using Microsoft.EntityFrameworkCore;
using PortfolioTracker.Application.Common.Interfaces;
using PortfolioTracker.Domain.Entities;

namespace PortfolioTracker.Application.Features.Dashboard;

public record SummaryResponse(
    decimal NetWorth, DateOnly? AsOf, decimal? ChangeAmount, decimal? ChangePct,
    decimal? UnrealizedGain, decimal? ProjectedAnnualIncome, int StaleAssets, int AssetCount,
    decimal? CostBasis = null, decimal? UnrealizedGainPct = null);
// Cost on chart DTOs follows "cost = market value when no cost basis was recorded" (see NetWorthMath.CostOrValue).
public record AllocationSlice(string Category, decimal Value, decimal Pct, decimal Cost = 0m);
public record CategoryAmount(string Category, decimal Value);
// Cost/Gain/GainPct cover only assets that have a cost basis (quantity x average cost); null when none do.
// ChartCost covers every asset (uncosted ones count at market value) so it is comparable to Total.
public record PortfolioSlice(Guid PortfolioId, string Name, decimal Total, decimal Pct, List<CategoryAmount> Categories,
    decimal? Cost = null, decimal? Gain = null, decimal? GainPct = null, decimal ChartCost = 0m);
public record HistoryPoint(DateOnly Date, decimal NetWorth, decimal CostBasis = 0m);
public record Mover(Guid AssetId, string Name, decimal Change, decimal? ChangePct);

// Net worth at a date = sum of each active asset's latest position on or before that date (carry-forward).
internal static class NetWorthMath
{
    public static decimal At(Dictionary<Guid, List<Position>> byAsset, DateOnly date) =>
        byAsset.Values.Sum(list => list.LastOrDefault(p => p.AsOfDate <= date)?.MarketValue ?? 0m);

    // Cost basis exists only when both quantity and average cost were recorded.
    public static decimal? CostOf(Position? p) =>
        p is { Quantity: { } q, AverageCost: { } c } ? q * c : null;

    // For charts: assets without a recorded cost count at market value (gain 0), so cost is comparable to net worth.
    public static decimal CostOrValue(Position? p) => p is null ? 0m : CostOf(p) ?? p.MarketValue;

    public static decimal CostAt(Dictionary<Guid, List<Position>> byAsset, DateOnly date) =>
        byAsset.Values.Sum(list => CostOrValue(list.LastOrDefault(p => p.AsOfDate <= date)));

    public static decimal? PctOf(decimal gain, decimal cost) => cost == 0 ? null : Math.Round(gain / cost * 100, 2);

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

        decimal unrealized = 0, costBasis = 0; var anyCost = false; decimal income = 0; var stale = 0;
        var today = DateOnly.FromDateTime(DateTime.Today);
        foreach (var a in assets)
        {
            var last = byAsset.GetValueOrDefault(a.Id)?.LastOrDefault();
            if (last is null) { stale++; continue; }
            if (today.DayNumber - last.AsOfDate.DayNumber > 45) stale++;
            if (NetWorthMath.CostOf(last) is { } cost)
            { unrealized += last.MarketValue - cost; costBasis += cost; anyCost = true; }
            if (a.YieldRatePct.HasValue) income += last.MarketValue * a.YieldRatePct.Value / 100m;
        }
        return new SummaryResponse(net, asOf, change, pct, anyCost ? unrealized : null,
            income > 0 ? Math.Round(income, 2) : null, stale, assets.Count,
            anyCost ? costBasis : null, anyCost ? NetWorthMath.PctOf(unrealized, costBasis) : null);
    }
}

public class GetAllocationHandler(IApplicationDbContext db)
{
    public async Task<List<AllocationSlice>> Handle(CancellationToken ct)
    {
        var assets = await db.Assets.Where(a => a.IsActive).ToListAsync(ct);
        var byAsset = await NetWorthMath.Load(db, assets.Select(a => a.Id), ct);
        var rows = assets
            .Select(a =>
            {
                var last = byAsset.GetValueOrDefault(a.Id)?.LastOrDefault();
                return new { a.Category, Value = last?.MarketValue ?? 0m, Cost = NetWorthMath.CostOrValue(last) };
            })
            .GroupBy(x => x.Category)
            .Select(g => new { Category = g.Key.ToString(), Value = g.Sum(x => x.Value), Cost = g.Sum(x => x.Cost) })
            .Where(x => x.Value > 0).OrderByDescending(x => x.Value).ToList();
        var total = rows.Sum(x => x.Value);
        return rows.Select(x => new AllocationSlice(x.Category, x.Value, total == 0 ? 0 : Math.Round(x.Value / total * 100, 2), x.Cost)).ToList();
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
            .Select(a =>
            {
                var last = byAsset.GetValueOrDefault(a.Id)?.LastOrDefault();
                return new { a.PortfolioId, a.Category, Value = last?.MarketValue ?? 0m, Cost = NetWorthMath.CostOf(last),
                    ChartCost = NetWorthMath.CostOrValue(last) };
            })
            .Where(x => x.Value > 0)
            .GroupBy(x => x.PortfolioId)
            .Select(g => new
            {
                PortfolioId = g.Key,
                Total = g.Sum(x => x.Value),
                ChartCost = g.Sum(x => x.ChartCost),
                Costed = g.Where(x => x.Cost.HasValue).ToList(),
                Categories = g.GroupBy(x => x.Category)
                    .Select(c => new CategoryAmount(c.Key.ToString(), c.Sum(x => x.Value)))
                    .OrderByDescending(c => c.Value).ToList()
            })
            .OrderByDescending(x => x.Total).ToList();

        var grand = groups.Sum(x => x.Total);
        return groups.Select(x =>
        {
            decimal? cost = null, gain = null, gainPct = null;
            if (x.Costed.Count > 0)
            {
                cost = x.Costed.Sum(c => c.Cost!.Value);
                gain = x.Costed.Sum(c => c.Value) - cost;
                gainPct = NetWorthMath.PctOf(gain.Value, cost.Value);
            }
            return new PortfolioSlice(
                x.PortfolioId, names.GetValueOrDefault(x.PortfolioId) ?? "", x.Total,
                grand == 0 ? 0 : Math.Round(x.Total / grand * 100, 2), x.Categories, cost, gain, gainPct, x.ChartCost);
        }).ToList();
    }
}

public class GetHistoryHandler(IApplicationDbContext db)
{
    public async Task<List<HistoryPoint>> Handle(CancellationToken ct)
    {
        var assets = await db.Assets.Where(a => a.IsActive).Select(a => a.Id).ToListAsync(ct);
        var byAsset = await NetWorthMath.Load(db, assets, ct);
        return byAsset.Values.SelectMany(l => l).Select(p => p.AsOfDate).Distinct().OrderBy(d => d)
            .Select(d => new HistoryPoint(d, NetWorthMath.At(byAsset, d), NetWorthMath.CostAt(byAsset, d))).ToList();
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
