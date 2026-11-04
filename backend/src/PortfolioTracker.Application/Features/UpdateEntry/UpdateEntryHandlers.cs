using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PortfolioTracker.Application.Common;
using PortfolioTracker.Application.Common.Exceptions;
using PortfolioTracker.Application.Common.Interfaces;
using PortfolioTracker.Domain.Entities;

namespace PortfolioTracker.Application.Features.UpdateEntry;

// One grid row: current state of an asset (latest position, carried forward).
public record GridRow(
    Guid AssetId, Guid PortfolioId, string PortfolioName, string AssetName, string? Ticker,
    string Category, string Unit, DateOnly? LastUpdated, int? DaysSinceUpdate,
    decimal? Quantity, decimal? AverageCost, decimal? Price, decimal? MarketValue);

// Fields left null mean "carry forward the latest value", never "clear".
// Trade* fields are optional: "Buy"/"Sell" with quantity + price (+ fee). The server derives the new
// quantity / average cost from lots, so Quantity/AverageCost must not be sent together with a trade.
public record EntryRow(
    Guid AssetId, decimal? Quantity, decimal? AverageCost, decimal? Price, decimal? MarketValue, string? Note,
    string? TradeSide = null, decimal? TradeQuantity = null, decimal? TradePrice = null, decimal? TradeFee = null,
    List<LotPick>? LotAllocations = null, decimal? TradeAmount = null);

public record SaveEntriesRequest(DateOnly Date, List<EntryRow> Rows);
public record RowResult(Guid AssetId, bool Ok, string? Error, decimal? MarketValue);
public record SaveEntriesResponse(int Saved, int Failed, List<RowResult> Results);

public class GetGridHandler(IApplicationDbContext db)
{
    public async Task<List<GridRow>> Handle(bool includeInactive, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var assets = await db.Assets
            .Where(a => includeInactive || a.IsActive)
            .Join(db.Portfolios, a => a.PortfolioId, p => p.Id, (a, p) => new { a, p })
            .Where(x => includeInactive || x.p.IsActive)
            .OrderBy(x => x.p.SortOrder).ThenBy(x => x.p.Name).ThenBy(x => x.a.Name)
            .ToListAsync(ct);

        var positions = await db.Positions.OrderByDescending(p => p.AsOfDate).ToListAsync(ct);
        var latest = positions.GroupBy(p => p.AssetId).ToDictionary(g => g.Key, g => g.First());

        return assets.Select(x =>
        {
            latest.TryGetValue(x.a.Id, out var pos);
            return new GridRow(x.a.Id, x.p.Id, x.p.Name, x.a.Name, x.a.Ticker,
                x.a.Category.ToString(), x.a.Unit.ToString(),
                pos?.AsOfDate, pos is null ? null : today.DayNumber - pos.AsOfDate.DayNumber,
                pos?.Quantity, pos?.AverageCost, pos?.Price, pos?.MarketValue);
        }).ToList();
    }
}

public class SaveEntriesHandler(IApplicationDbContext db, ICurrentUserService current)
{
    public async Task<SaveEntriesResponse> Handle(SaveEntriesRequest req, CancellationToken ct)
    {
        var (response, _) = await Stage(req, ct);
        // One SaveChanges = one DB transaction for all valid rows.
        await db.SaveChangesAsync(ct);
        return response;
    }

    // Plans and tracks every row in the db context without saving, so a caller can attach more entities
    // (e.g. a gold receipt) to the same SaveChanges. Also returns the Buy/Sell transaction created per asset.
    public async Task<(SaveEntriesResponse Response, Dictionary<Guid, Transaction> Trades)> Stage(SaveEntriesRequest req, CancellationToken ct)
    {
        var trades = new Dictionary<Guid, Transaction>();
        if (req.Rows is null || req.Rows.Count == 0) throw new ValidationException("ไม่มีรายการที่จะบันทึก");
        var userId = current.UserId!.Value;
        var date = req.Date;

        var ids = req.Rows.Select(r => r.AssetId).Distinct().ToList();
        var assets = await db.Assets.Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        var positions = await db.Positions.Where(p => ids.Contains(p.AssetId)).ToListAsync(ct);

        var results = new List<RowResult>();
        foreach (var row in req.Rows)
        {
            if (!assets.TryGetValue(row.AssetId, out var asset))
            {
                results.Add(new RowResult(row.AssetId, false, "ไม่พบสินทรัพย์", null));
                continue;
            }
            var mine = positions.Where(p => p.AssetId == row.AssetId).ToList();
            var latest = mine.OrderByDescending(p => p.AsOfDate).FirstOrDefault();

            var quantity = row.Quantity ?? latest?.Quantity;
            var averageCost = row.AverageCost ?? latest?.AverageCost;
            var price = row.Price ?? latest?.Price;

            Transaction? tradeTxn = null;
            if (row.TradeSide is not null)
            {
                try
                {
                    var trade = await PlanTradeAsync(asset, row, latest, date, ct);
                    quantity = trade.Quantity; averageCost = trade.AverageCost; price = trade.Price;
                    tradeTxn = trade.Txn;
                    trades[asset.Id] = trade.Txn;
                }
                catch (ValidationException ex)
                {
                    results.Add(new RowResult(row.AssetId, false, ex.Message, null));
                    continue;
                }
            }

            // An explicit MarketValue wins (deposit/cash assets); else qty x price; else carry forward.
            decimal? marketValue = row.MarketValue
                ?? (quantity.HasValue && price.HasValue ? quantity.Value * price.Value : latest?.MarketValue);
            if (marketValue is null)
            {
                results.Add(new RowResult(row.AssetId, false, "กรอกมูลค่า หรือกรอกทั้งจำนวนและราคา", null));
                continue;
            }

            var changes = new Dictionary<string, object?>();
            void Track(string f, decimal? o, decimal? n) { if (o != n) changes[f] = new { old = o, @new = n }; }
            Track("quantity", latest?.Quantity, quantity);
            Track("averageCost", latest?.AverageCost, averageCost);
            Track("price", latest?.Price, price);
            Track("marketValue", latest?.MarketValue, marketValue);

            // Same-day re-save overwrites the position (1 position per asset per day).
            var pos = mine.FirstOrDefault(p => p.AsOfDate == date);
            if (pos is null)
            {
                pos = new Position { Id = Guid.CreateVersion7(), AssetId = asset.Id, UserId = userId, AsOfDate = date, CreatedAt = DateTimeOffset.UtcNow };
                db.Positions.Add(pos);
                positions.Add(pos);
            }
            pos.Quantity = quantity; pos.AverageCost = averageCost; pos.Price = price;
            pos.MarketValue = marketValue.Value;
            if (row.Note is not null) pos.Note = row.Note;

            if (tradeTxn is not null) db.Transactions.Add(tradeTxn);

            var txn = await db.Transactions.FirstOrDefaultAsync(
                t => t.AssetId == asset.Id && t.TxnDate == date && t.Type == TransactionType.Adjust, ct);
            if (txn is null)
            {
                txn = new Transaction { Id = Guid.CreateVersion7(), PortfolioId = asset.PortfolioId, UserId = userId, AssetId = asset.Id, TxnDate = date, Type = TransactionType.Adjust, CreatedAt = DateTimeOffset.UtcNow };
                db.Transactions.Add(txn);
            }
            txn.Amount = marketValue.Value;
            txn.Meta = JsonSerializer.Serialize(new { changes, source = "manual" });
            if (row.Note is not null) txn.Note = row.Note;
            txn.UpdatedAt = DateTimeOffset.UtcNow;

            results.Add(new RowResult(row.AssetId, true, null, marketValue));
        }

        return (new SaveEntriesResponse(results.Count(r => r.Ok), results.Count(r => !r.Ok), results), trades);
    }

    static readonly HashSet<AssetCategory> NoTrade =
        [AssetCategory.Deposit, AssetCategory.CashOnHand, AssetCategory.PortCash, AssetCategory.P2PLending, AssetCategory.Lottery];

    record PlannedTrade(decimal Quantity, decimal AverageCost, decimal Price, Transaction Txn);

    // Validates a Buy/Sell and derives the new quantity, lot-based average cost and the trade row (not yet added to the db).
    async Task<PlannedTrade> PlanTradeAsync(Asset asset, EntryRow row, Position? latest, DateOnly date, CancellationToken ct)
    {
        if (NoTrade.Contains(asset.Category)) throw new ValidationException("หมวดนี้ไม่รองรับซื้อ/ขาย ให้กรอกเป็นมูลค่าแทน");
        if (!Enum.TryParse<TransactionType>(row.TradeSide, true, out var side) || side is not (TransactionType.Buy or TransactionType.Sell))
            throw new ValidationException("ประเภทรายการต้องเป็น Buy หรือ Sell");
        if (row.Quantity is not null || row.AverageCost is not null)
            throw new ValidationException("ไม่ต้องกรอกจำนวน/ต้นทุนเฉลี่ยพร้อมรายการซื้อขาย ระบบคำนวณให้");
        var qty = row.TradeQuantity ?? 0;
        if (qty <= 0) throw new ValidationException("จำนวนที่ซื้อ/ขายต้องมากกว่า 0");
        var price = row.TradePrice ?? row.Price ?? 0;
        if (price <= 0) throw new ValidationException("กรอกราคาที่ซื้อ/ขาย");
        var fee = row.TradeFee ?? 0;
        if (fee < 0) throw new ValidationException("ค่าธรรมเนียมต้องไม่ติดลบ");

        var trades = await db.Transactions
            .Where(t => t.AssetId == asset.Id && (t.Type == TransactionType.Buy || t.Type == TransactionType.Sell))
            .ToListAsync(ct);
        if (trades.Count > 0 && date < trades.Max(t => t.TxnDate))
            throw new ValidationException("วันที่ต้องไม่ก่อนรายการซื้อขายล่าสุดของสินทรัพย์นี้");

        var lots = LotMath.BuildLots(trades, await db.Positions.Where(p => p.AssetId == asset.Id).ToListAsync(ct));
        var now = DateTimeOffset.UtcNow;
        var txn = new Transaction
        {
            Id = Guid.CreateVersion7(), PortfolioId = asset.PortfolioId, UserId = asset.UserId, AssetId = asset.Id,
            TxnDate = date, Type = side, Quantity = qty, Price = price, Fee = fee, Note = row.Note,
            CreatedAt = now, UpdatedAt = now
        };

        if (row.TradeAmount is <= 0) throw new ValidationException("จำนวนเงินต้องมากกว่า 0");
        if (side == TransactionType.Buy)
        {
            // An explicit TradeAmount (e.g. a gold-savings receipt) wins over qty x price + fee.
            txn.Amount = row.TradeAmount ?? qty * price + fee;
            txn.Meta = JsonSerializer.Serialize(new { source = "manual" });
            var held = LotMath.Held(lots);
            var total = held + qty;
            var avg = (LotMath.AverageCost(lots) * held + txn.Amount) / total;
            return new PlannedTrade(total, avg, price, txn);
        }

        var alloc = row.LotAllocations is { Count: > 0 }
            ? LotMath.AllocateSpecific(lots, row.LotAllocations, qty)
            : LotMath.AllocateFifo(lots, qty);
        txn.Amount = qty * price - fee;
        txn.RealizedGain = LotMath.RealizedGain(qty, price, fee, alloc);
        txn.Meta = LotMath.SerializeAllocations(alloc);
        var left = LotMath.Apply(lots, alloc);
        var remaining = LotMath.Held(left);
        var avgAfter = remaining > 0 ? LotMath.AverageCost(left) : latest?.AverageCost ?? 0;
        return new PlannedTrade(remaining, avgAfter, price, txn);
    }
}
