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
    decimal? Quantity, decimal? TotalCost, decimal? AverageCost, decimal? Price, decimal? MarketValue,
    decimal? CalcTotalCost, bool CostAdjusted, bool IsCostManual = false, decimal? ManualTotalCost = null);

// Fields left null mean "carry forward the latest value", never "clear".
// Trade* fields are optional: "Buy"/"Sell" with quantity + price (+ fee). The server derives the new
// quantity / total cost from lots, so Quantity/TotalCost/AverageCost must not be sent together with a trade.
// Cost: type TotalCost OR AverageCost (the other derives) = Manual; CostMode "auto" / "manual" switches an existing row
// between the system value and the user's remembered value; null keeps whatever the row had.
public record EntryRow(
    Guid AssetId, decimal? Quantity, decimal? TotalCost, decimal? Price, decimal? MarketValue, string? Note,
    string? TradeSide = null, decimal? TradeQuantity = null, decimal? TradePrice = null, decimal? TradeFee = null,
    List<LotPick>? LotAllocations = null, decimal? TradeAmount = null, Guid? CashAssetId = null,
    decimal? AverageCost = null, string? CostMode = null);

public record SaveEntriesRequest(DateOnly Date, List<EntryRow> Rows);
public record RowResult(Guid AssetId, bool Ok, string? Error, decimal? MarketValue);
public record SaveEntriesResponse(int Saved, int Failed, List<RowResult> Results, List<string>? Warnings = null);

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
                pos?.Quantity, pos?.TotalCost,
                pos?.AverageCost ?? (pos is { Quantity: > 0, TotalCost: { } tc } ? tc / pos.Quantity : null),
                pos?.Price, pos?.MarketValue,
                pos?.CalcTotalCost, pos is { IsCostManual: true }, pos?.IsCostManual ?? false, pos?.ManualTotalCost);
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

        // Cash accounts a Buy/Sell may be paid from / settled into (the paired Withdraw/Deposit leg).
        var cashIds = req.Rows.Where(r => r.TradeSide is not null && r.CashAssetId is not null)
            .Select(r => r.CashAssetId!.Value).Distinct().ToList();
        var cashAssets = cashIds.Count == 0
            ? new Dictionary<Guid, Asset>()
            : await db.Assets.Where(a => cashIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        var cashLegs = new List<CashLeg>();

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
            // calcTotal = the system's own value. It chains from the previous row's system value; a plain quantity edit keeps
            // the per-unit cost, so it scales with the new quantity. The user's value lives in manualTotal and is the
            // effective TotalCost only while isManual (Manual); switching to Auto uses calcTotal but keeps manualTotal.
            var calcTotal = latest is null ? null : latest.CalcTotalCost ?? latest.TotalCost;
            var isManual = latest?.IsCostManual ?? false;
            var manualTotal = latest?.ManualTotalCost;
            decimal? typedAvg = null;
            if (row.Quantity is { } newQty)
            {
                if (latest is { Quantity: > 0 })
                {
                    var factor = newQty / latest.Quantity!.Value;
                    if (calcTotal is { } c0) calcTotal = Math.Round(c0 * factor, 2, MidpointRounding.AwayFromZero);
                    if (manualTotal is { } m0) manualTotal = Math.Round(m0 * factor, 2, MidpointRounding.AwayFromZero);
                }
                else { calcTotal = null; manualTotal = null; isManual = false; } // nothing held before: the old cost is meaningless
            }
            if (row.TradeSide is null)
            {
                string? costError = null;
                if (row.TotalCost is not null && row.AverageCost is not null)
                    costError = "กรอกต้นทุนรวมหรือต้นทุนเฉลี่ยอย่างใดอย่างหนึ่ง ไม่ต้องกรอกทั้งคู่";
                else if (row.TotalCost is { } typedTotal) { isManual = true; manualTotal = Math.Round(typedTotal, 2, MidpointRounding.AwayFromZero); }
                else if (row.AverageCost is { } av)
                {
                    if (quantity is > 0) { isManual = true; typedAvg = av; manualTotal = Math.Round(av * quantity.Value, 2, MidpointRounding.AwayFromZero); }
                    else costError = "ต้องมีจำนวนก่อนจึงจะกรอกต้นทุนเฉลี่ยได้";
                }
                else if (row.CostMode is "manual")
                {
                    if (manualTotal is null) costError = "ยังไม่มีต้นทุนที่ปรับไว้ให้กลับไปใช้";
                    else isManual = true;
                }
                else if (row.CostMode is "auto") isManual = false;
                else if (row.CostMode is not null) costError = "โหมดต้นทุนต้องเป็น auto หรือ manual";

                if (costError is not null)
                {
                    results.Add(new RowResult(row.AssetId, false, costError, null));
                    continue;
                }
            }
            if (isManual && manualTotal is null) isManual = false;
            var totalCost = isManual ? manualTotal : calcTotal;
            var price = row.Price ?? latest?.Price;

            Transaction? tradeTxn = null;
            Asset? cashAsset = null;
            if (row.TradeSide is not null)
            {
                try
                {
                    if (row.CashAssetId is Guid cashId)
                    {
                        if (!cashAssets.TryGetValue(cashId, out cashAsset)) throw new ValidationException("ไม่พบบัญชีเงินสด/เงินฝากที่เลือก");
                        if (cashAsset.Id == asset.Id || !CashCategories.Contains(cashAsset.Category))
                            throw new ValidationException("บัญชีที่เลือกต้องเป็นเงินสด/เงินฝาก/เงินสดค้างพอร์ต");
                        // The cash balance is adjusted by the trade itself; typing it again in the same save would double count.
                        if (req.Rows.Any(r => r.AssetId == cashId && (r.MarketValue is not null || r.Quantity is not null)))
                            throw new ValidationException("ไม่ต้องกรอกยอดบัญชีเงินสดที่เลือก ระบบหัก/เพิ่มให้จากรายการซื้อขาย");
                    }
                    var trade = await PlanTradeAsync(asset, row, latest, date, ct);
                    quantity = trade.Quantity; totalCost = trade.TotalCost; calcTotal = trade.TotalCost; price = trade.Price;
                    isManual = false; manualTotal = null; typedAvg = null; // a trade resets the cost to Auto
                    tradeTxn = trade.Txn;
                    trades[asset.Id] = trade.Txn;
                }
                catch (ValidationException ex)
                {
                    results.Add(new RowResult(row.AssetId, false, ex.Message, null));
                    continue;
                }
            }

            var avgCost = typedAvg ?? (quantity is > 0 && totalCost is { } tcx ? Math.Round(tcx / quantity.Value, 6, MidpointRounding.AwayFromZero) : (decimal?)null);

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
            Track("totalCost", latest?.TotalCost, totalCost);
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
            pos.Quantity = quantity; pos.TotalCost = totalCost; pos.AverageCost = avgCost; pos.CalcTotalCost = calcTotal;
            pos.IsCostManual = isManual; pos.ManualTotalCost = manualTotal; pos.Price = price;
            pos.MarketValue = marketValue.Value;
            if (row.Note is not null) pos.Note = row.Note;

            if (tradeTxn is not null)
            {
                db.Transactions.Add(tradeTxn);
                if (cashAsset is not null)
                {
                    tradeTxn.TransferGroupId = Guid.CreateVersion7();
                    cashLegs.Add(new CashLeg(cashAsset, tradeTxn, asset.Name));
                }
            }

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

        var warnings = await ApplyCashLegsAsync(cashLegs, positions, date, userId, ct);
        return (new SaveEntriesResponse(results.Count(r => r.Ok), results.Count(r => !r.Ok), results, warnings.Count > 0 ? warnings : null), trades);
    }

    static readonly HashSet<AssetCategory> NoTrade =
        [AssetCategory.Deposit, AssetCategory.CashOnHand, AssetCategory.PortCash, AssetCategory.P2PLending, AssetCategory.Lottery];

    // Accounts a trade can settle against.
    internal static readonly HashSet<AssetCategory> CashCategories =
        [AssetCategory.Deposit, AssetCategory.CashOnHand, AssetCategory.PortCash];

    record CashLeg(Asset Cash, Transaction Trade, string TradeAssetName);

    // For each trade paid from / settled into a cash account: write the paired Withdraw (Buy) or Deposit (Sell)
    // transaction in the trade's TransferGroupId and move that account's balance. A balance that goes negative is
    // allowed but reported, since it usually means the cash account has not been updated yet.
    async Task<List<string>> ApplyCashLegsAsync(List<CashLeg> legs, List<Position> tracked, DateOnly date, Guid userId, CancellationToken ct)
    {
        var warnings = new List<string>();
        var byCash = new Dictionary<Guid, List<Position>>();
        foreach (var leg in legs)
        {
            var cash = leg.Cash;
            if (!byCash.TryGetValue(cash.Id, out var list))
            {
                list = tracked.Where(p => p.AssetId == cash.Id).ToList();
                if (list.Count == 0) list = await db.Positions.Where(p => p.AssetId == cash.Id).ToListAsync(ct);
                byCash[cash.Id] = list;
            }

            var basis = list.Where(p => p.AsOfDate <= date).OrderByDescending(p => p.AsOfDate).FirstOrDefault();
            var isBuy = leg.Trade.Type == TransactionType.Buy;
            var amount = Math.Round(leg.Trade.Amount, 2, MidpointRounding.AwayFromZero); // same value the column stores
            var balance = (basis?.MarketValue ?? 0m) + (isBuy ? -amount : amount);

            var pos = list.FirstOrDefault(p => p.AsOfDate == date);
            if (pos is null)
            {
                pos = new Position
                {
                    Id = Guid.CreateVersion7(), AssetId = cash.Id, UserId = userId, AsOfDate = date, CreatedAt = DateTimeOffset.UtcNow,
                    Quantity = basis?.Quantity, TotalCost = basis?.TotalCost, AverageCost = basis?.AverageCost, CalcTotalCost = basis?.CalcTotalCost,
                    IsCostManual = basis?.IsCostManual ?? false, ManualTotalCost = basis?.ManualTotalCost, Price = basis?.Price
                };
                db.Positions.Add(pos);
                list.Add(pos);
            }
            pos.MarketValue = balance;

            db.Transactions.Add(new Transaction
            {
                Id = Guid.CreateVersion7(), PortfolioId = cash.PortfolioId, UserId = userId, AssetId = cash.Id, TxnDate = date,
                Type = isBuy ? TransactionType.Withdraw : TransactionType.Deposit, Amount = amount,
                TransferGroupId = leg.Trade.TransferGroupId,
                Meta = JsonSerializer.Serialize(new { source = "trade-cash", tradeTxnId = leg.Trade.Id }),
                Note = $"{(isBuy ? "Buy" : "Sell")} {leg.TradeAssetName}",
                CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
            });

            if (list.Any(p => p.AsOfDate > date))
                warnings.Add($"บัญชี {cash.Name} มียอดหลังวันที่ {date:yyyy-MM-dd} อยู่แล้ว — ยอดหลังจากนั้นไม่ถูกคำนวณใหม่ ให้ตรวจสอบ");
            if (balance < 0) warnings.Add($"บัญชี {cash.Name} ติดลบ ({balance:N2}) — อย่าลืมอัปเดตยอดเงิน");
        }
        return warnings.Distinct().ToList();
    }

    // TotalCost is null when nothing is held afterwards (a full sell): the cost basis is then unknown, not 0.
    record PlannedTrade(decimal Quantity, decimal? TotalCost, decimal Price, Transaction Txn);

    // Validates a Buy/Sell and derives the new quantity, lot-based average cost and the trade row (not yet added to the db).
    async Task<PlannedTrade> PlanTradeAsync(Asset asset, EntryRow row, Position? latest, DateOnly date, CancellationToken ct)
    {
        if (NoTrade.Contains(asset.Category)) throw new ValidationException("หมวดนี้ไม่รองรับซื้อ/ขาย ให้กรอกเป็นมูลค่าแทน");
        if (!Enum.TryParse<TransactionType>(row.TradeSide, true, out var side) || side is not (TransactionType.Buy or TransactionType.Sell))
            throw new ValidationException("ประเภทรายการต้องเป็น Buy หรือ Sell");
        if (row.Quantity is not null || row.TotalCost is not null || row.AverageCost is not null)
            throw new ValidationException("ไม่ต้องกรอกจำนวน/ต้นทุนพร้อมรายการซื้อขาย ระบบคำนวณให้");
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
            var total = LotMath.Held(lots) + qty;
            // Build on the latest effective total (keeps a manual adjustment); fall back to the lots when none is held.
            var basisCost = latest is { Quantity: > 0, TotalCost: { } lt } ? lt : LotMath.TotalCost(lots);
            return new PlannedTrade(total, Math.Round(basisCost + txn.Amount, 2, MidpointRounding.AwayFromZero), price, txn);
        }

        var alloc = row.LotAllocations is { Count: > 0 }
            ? LotMath.AllocateSpecific(lots, row.LotAllocations, qty)
            : LotMath.AllocateFifo(lots, qty);
        txn.Amount = qty * price - fee;
        if (txn.Amount <= 0) throw new ValidationException("ยอดขายสุทธิต้องมากกว่า 0 (ตรวจราคา/ค่าธรรมเนียม)");
        txn.RealizedGain = LotMath.RealizedGain(qty, price, fee, alloc);
        txn.Meta = LotMath.SerializeAllocations(alloc);
        var left = LotMath.Apply(lots, alloc);
        var remaining = LotMath.Held(left);
        // Remove only the cost of the consumed lots from the latest effective total (keeps a manual adjustment).
        decimal? costAfter = null;
        if (remaining > 0)
        {
            var consumed = LotMath.TotalCost(lots) - LotMath.TotalCost(left);
            var basisCost = latest is { Quantity: > 0, TotalCost: { } lt } ? lt : LotMath.TotalCost(lots);
            costAfter = Math.Round(basisCost - consumed, 2, MidpointRounding.AwayFromZero);
        }
        return new PlannedTrade(remaining, costAfter, price, txn);
    }
}
