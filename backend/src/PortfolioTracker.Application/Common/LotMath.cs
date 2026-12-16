using System.Text.Json;
using PortfolioTracker.Application.Common.Exceptions;
using PortfolioTracker.Domain.Entities;

namespace PortfolioTracker.Application.Common;

// One tax lot. TxnId == null is the "opening" lot: holdings that predate any Buy row.
public record Lot(Guid? TxnId, DateOnly Date, decimal Quantity, decimal UnitCost, decimal Remaining);

// A slice of a lot consumed by a sale. Stored in the Sell row's meta.
public record LotAllocation(Guid? LotTxnId, decimal Quantity, decimal UnitCost);

public record LotPick(Guid? LotTxnId, decimal Quantity);

// Lots are derived from Buy transactions (no table). All money maths is decimal.
public static class LotMath
{
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static decimal Held(IEnumerable<Lot> lots) => lots.Sum(l => l.Remaining);

    public static decimal AverageCost(IEnumerable<Lot> lots)
    {
        var list = lots.Where(l => l.Remaining > 0).ToList();
        var qty = list.Sum(l => l.Remaining);
        return qty == 0 ? 0 : list.Sum(l => l.Remaining * l.UnitCost) / qty;
    }

    public static decimal TotalCost(IEnumerable<Lot> lots) =>
        lots.Where(l => l.Remaining > 0).Sum(l => l.Remaining * l.UnitCost);

    public static string SerializeAllocations(IEnumerable<LotAllocation> allocations) =>
        JsonSerializer.Serialize(new { allocations, source = "manual" }, Json);

    public static List<LotAllocation> ReadAllocations(string? meta)
    {
        if (string.IsNullOrWhiteSpace(meta)) return [];
        try
        {
            using var doc = JsonDocument.Parse(meta);
            if (!doc.RootElement.TryGetProperty("allocations", out var arr) || arr.ValueKind != JsonValueKind.Array) return [];
            return arr.EnumerateArray().Select(e => new LotAllocation(
                e.TryGetProperty("lotTxnId", out var id) && id.ValueKind == JsonValueKind.String ? id.GetGuid() : null,
                e.GetProperty("quantity").GetDecimal(),
                e.GetProperty("unitCost").GetDecimal())).ToList();
        }
        catch (JsonException) { return []; }
    }

    // Lots of one asset: opening lot first, then Buy rows oldest first. Pass the asset's Buy and Sell rows and all its positions.
    // The opening lot is the position held before the first trade (the latest one overall while no trade exists yet).
    public static List<Lot> BuildLots(IEnumerable<Transaction> trades, IEnumerable<Position> positions)
    {
        var all = trades.ToList();
        var consumed = new Dictionary<Guid, decimal>();
        decimal consumedOpening = 0;
        foreach (var sell in all.Where(t => t.Type == TransactionType.Sell))
            foreach (var a in ReadAllocations(sell.Meta))
            {
                if (a.LotTxnId is Guid id) consumed[id] = consumed.GetValueOrDefault(id) + a.Quantity;
                else consumedOpening += a.Quantity;
            }

        var lots = new List<Lot>();
        var ordered = positions.OrderBy(p => p.AsOfDate).ToList();
        var basis = all.Count == 0
            ? ordered.LastOrDefault()
            : ordered.LastOrDefault(p => p.AsOfDate < all.Min(t => t.TxnDate));
        var opening = Math.Max(0, (basis?.Quantity ?? 0) - consumedOpening);
        if (basis is not null && opening > 0)
        {
            var basisQty = basis.Quantity ?? 0;
            var unitCost = basisQty > 0 ? (basis.TotalCost ?? 0) / basisQty : 0;
            lots.Add(new Lot(null, basis.AsOfDate, basisQty, unitCost, opening));
        }

        lots.AddRange(all.Where(t => t.Type == TransactionType.Buy && t.Quantity > 0)
            .OrderBy(t => t.TxnDate).ThenBy(t => t.CreatedAt)
            .Select(t => new Lot(t.Id, t.TxnDate, t.Quantity!.Value,
                t.Amount / t.Quantity.Value, Math.Max(0, t.Quantity.Value - consumed.GetValueOrDefault(t.Id)))));
        return lots;
    }

    // FIFO: oldest lot first (the opening lot sorts first by construction).
    public static List<LotAllocation> AllocateFifo(IReadOnlyList<Lot> lots, decimal quantity)
    {
        EnsureEnough(lots, quantity);
        var result = new List<LotAllocation>();
        var left = quantity;
        foreach (var lot in lots)
        {
            if (left <= 0) break;
            if (lot.Remaining <= 0) continue;
            var take = Math.Min(left, lot.Remaining);
            result.Add(new LotAllocation(lot.TxnId, take, lot.UnitCost));
            left -= take;
        }
        return result;
    }

    public static List<LotAllocation> AllocateSpecific(IReadOnlyList<Lot> lots, IReadOnlyList<LotPick> picks, decimal quantity)
    {
        EnsureEnough(lots, quantity);
        var result = new List<LotAllocation>();
        foreach (var group in picks.Where(p => p.Quantity != 0).GroupBy(p => p.LotTxnId))
        {
            var lot = lots.FirstOrDefault(l => l.TxnId == group.Key)
                ?? throw new ValidationException("ไม่พบ lot ที่เลือก");
            var take = group.Sum(p => p.Quantity);
            if (take < 0) throw new ValidationException("จำนวนที่ตัดจาก lot ต้องไม่ติดลบ");
            if (take > lot.Remaining) throw new ValidationException("ตัด lot เกินจำนวนที่เหลือ");
            result.Add(new LotAllocation(lot.TxnId, take, lot.UnitCost));
        }
        if (result.Sum(a => a.Quantity) != quantity)
            throw new ValidationException("จำนวนที่เลือกจาก lot ต้องเท่ากับจำนวนที่ขาย");
        return result;
    }

    // Lots after the allocations are taken out (used to recompute the average cost).
    public static List<Lot> Apply(IEnumerable<Lot> lots, IEnumerable<LotAllocation> allocations)
    {
        var taken = allocations.ToList();
        return lots.Select(l => l with
        {
            Remaining = l.Remaining - taken.Where(a => a.LotTxnId == l.TxnId).Sum(a => a.Quantity)
        }).ToList();
    }

    public static decimal RealizedGain(decimal quantity, decimal price, decimal fee, IEnumerable<LotAllocation> allocations) =>
        quantity * price - fee - allocations.Sum(a => a.Quantity * a.UnitCost);

    static void EnsureEnough(IReadOnlyList<Lot> lots, decimal quantity)
    {
        if (quantity <= 0) throw new ValidationException("จำนวนที่ขายต้องมากกว่า 0");
        if (quantity > Held(lots)) throw new ValidationException("ขายเกินจำนวนที่ถืออยู่");
    }
}
