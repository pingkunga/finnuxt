using Microsoft.EntityFrameworkCore;
using PortfolioTracker.Application.Common;
using PortfolioTracker.Application.Common.Exceptions;
using PortfolioTracker.Application.Common.Interfaces;
using PortfolioTracker.Application.Features.Transactions;
using PortfolioTracker.Application.Features.UpdateEntry;
using PortfolioTracker.Domain.Entities;

namespace PortfolioTracker.Application.Features.Gold;

public record GoldPurchaseRequest(
    Guid AssetId, DateOnly Date, decimal AmountPaid, decimal PricePerBaht, string? ExternalRef = null, string? Note = null,
    Guid? CashAssetId = null);

public record GoldPurchaseDto(
    Guid Id, Guid AssetId, Guid TransactionId, DateOnly Date, decimal AmountPaid, decimal PricePerBaht,
    decimal Grams, string? ExternalRef, string? Note, Guid? CashAssetId = null, List<string>? Warnings = null);

static class GoldMapping
{
    public static GoldPurchaseDto ToDto(GoldPurchase p, Guid? cashAssetId = null, List<string>? warnings = null) =>
        new(p.Id, p.AssetId, p.TransactionId, p.PurchaseDate, p.AmountPaid, p.PricePerBaht, p.Grams, p.ExternalRef, p.Note,
            cashAssetId, warnings);

    // The cash account a Buy was paid from = the Withdraw leg sharing its TransferGroupId.
    public static async Task<Dictionary<Guid, Guid>> CashByTransaction(IApplicationDbContext db, IEnumerable<Guid> txnIds, CancellationToken ct)
    {
        var ids = txnIds.ToList();
        var groups = await db.Transactions.Where(t => ids.Contains(t.Id) && t.TransferGroupId != null)
            .Select(t => new { t.Id, t.TransferGroupId }).ToListAsync(ct);
        if (groups.Count == 0) return [];
        var gids = groups.Select(g => g.TransferGroupId).ToList();
        var legs = await db.Transactions.Where(t => gids.Contains(t.TransferGroupId) && t.Type == TransactionType.Withdraw && t.AssetId != null)
            .Select(t => new { t.TransferGroupId, t.AssetId }).ToListAsync(ct);
        return groups.Where(g => legs.Any(l => l.TransferGroupId == g.TransferGroupId))
            .ToDictionary(g => g.Id, g => legs.First(l => l.TransferGroupId == g.TransferGroupId).AssetId!.Value);
    }
}

public class AddGoldPurchaseHandler(IApplicationDbContext db, ICurrentUserService current, SaveEntriesHandler save)
{
    public async Task<GoldPurchaseDto> Handle(GoldPurchaseRequest req, CancellationToken ct)
    {
        if (req.AmountPaid <= 0) throw new ValidationException("จำนวนเงินต้องมากกว่า 0");
        if (req.PricePerBaht <= 0) throw new ValidationException("ราคาต่อบาททองต้องมากกว่า 0");

        var asset = await db.Assets.FirstOrDefaultAsync(a => a.Id == req.AssetId, ct)
            ?? throw new NotFoundException("Asset not found.");
        if (asset.Category != AssetCategory.GoldSaving)
            throw new ValidationException("สินทรัพย์นี้ไม่ใช่ทองออม (GoldSaving)");

        var extRef = string.IsNullOrWhiteSpace(req.ExternalRef) ? null : req.ExternalRef.Trim();
        if (extRef is not null && await db.GoldPurchases.AnyAsync(g => g.ExternalRef == extRef, ct))
            throw new ValidationException("เลขอ้างอิงนี้ถูกบันทึกไว้แล้ว");

        var grams = GoldWeight.GramsFor(req.AmountPaid, req.PricePerBaht);
        if (grams <= 0) throw new ValidationException("จำนวนเงินน้อยเกินไป");

        // Reuse the Update-Entry trade flow (lots, average cost, position, Adjust snapshot) with the exact amount paid.
        var row = new EntryRow(asset.Id, null, null, null, null, req.Note,
            "Buy", grams, req.AmountPaid / grams, 0, null, req.AmountPaid, req.CashAssetId);
        var (resp, trades) = await save.Stage(new SaveEntriesRequest(req.Date, [row]), ct);
        var result = resp.Results[0];
        if (!result.Ok || !trades.TryGetValue(asset.Id, out var txn))
            throw new ValidationException(result.Error ?? "บันทึกไม่สำเร็จ");

        var purchase = new GoldPurchase
        {
            Id = Guid.CreateVersion7(), UserId = current.UserId!.Value, AssetId = asset.Id, TransactionId = txn.Id,
            PurchaseDate = req.Date, AmountPaid = req.AmountPaid, PricePerBaht = req.PricePerBaht, Grams = grams,
            ExternalRef = extRef, Note = req.Note, CreatedAt = DateTimeOffset.UtcNow
        };
        db.GoldPurchases.Add(purchase);
        await db.SaveChangesAsync(ct); // trade + position + receipt in one DB transaction
        return GoldMapping.ToDto(purchase, req.CashAssetId, resp.Warnings);
    }
}

public class ListGoldPurchasesHandler(IApplicationDbContext db)
{
    public async Task<List<GoldPurchaseDto>> Handle(Guid? assetId, CancellationToken ct)
    {
        var q = db.GoldPurchases.AsQueryable();
        if (assetId is Guid id) q = q.Where(g => g.AssetId == id);
        var rows = await q.OrderByDescending(g => g.PurchaseDate).ThenByDescending(g => g.CreatedAt).ToListAsync(ct);
        var cash = await GoldMapping.CashByTransaction(db, rows.Select(r => r.TransactionId), ct);
        return rows.Select(r => GoldMapping.ToDto(r, cash.TryGetValue(r.TransactionId, out var c) ? c : null)).ToList();
    }
}

public class DeleteGoldPurchaseHandler(IApplicationDbContext db, DeleteTransactionHandler deleteTxn)
{
    // The receipt cascades with its Buy transaction, so deleting the transaction (with its lot checks) is the delete.
    public async Task<DeleteTransactionResponse> Handle(Guid id, CancellationToken ct)
    {
        var p = await db.GoldPurchases.FirstOrDefaultAsync(g => g.Id == id, ct)
            ?? throw new NotFoundException("Gold purchase not found.");
        return await deleteTxn.Handle(p.TransactionId, ct);
    }
}

public class UpdateGoldPurchaseHandler(
    IApplicationDbContext db, AddGoldPurchaseHandler add, DeleteTransactionHandler deleteTxn)
{
    // A receipt is the Buy lot's mirror, so an edit is "replace the lot": validate everything that could fail
    // first, then delete the old Buy and add the corrected one on the same date (asset + date are not editable —
    // the position/Adjust of that day is simply overwritten, so no stale rows are left behind).
    public async Task<GoldPurchaseDto> Handle(Guid id, GoldPurchaseRequest req, CancellationToken ct)
    {
        var old = await db.GoldPurchases.FirstOrDefaultAsync(g => g.Id == id, ct)
            ?? throw new NotFoundException("Gold purchase not found.");

        if (req.AmountPaid <= 0) throw new ValidationException("จำนวนเงินต้องมากกว่า 0");
        if (req.PricePerBaht <= 0) throw new ValidationException("ราคาต่อบาททองต้องมากกว่า 0");
        if (GoldWeight.GramsFor(req.AmountPaid, req.PricePerBaht) <= 0) throw new ValidationException("จำนวนเงินน้อยเกินไป");

        var extRef = string.IsNullOrWhiteSpace(req.ExternalRef) ? null : req.ExternalRef.Trim();
        if (extRef is not null && await db.GoldPurchases.AnyAsync(g => g.ExternalRef == extRef && g.Id != id, ct))
            throw new ValidationException("เลขอ้างอิงนี้ถูกบันทึกไว้แล้ว");

        // Re-adding is refused when a later Buy/Sell exists (trade-date order), and deleting is refused when a Sell
        // consumed this lot — check both up front so a failed edit never leaves the lot deleted.
        var laterTrade = await db.Transactions.AnyAsync(t => t.AssetId == old.AssetId && t.Id != old.TransactionId
            && (t.Type == TransactionType.Buy || t.Type == TransactionType.Sell) && t.TxnDate > old.PurchaseDate, ct);
        if (laterTrade) throw new ValidationException("แก้ไขได้เฉพาะรายการซื้อล่าสุดของสินทรัพย์นี้");

        // Validate the new cash account before anything is deleted (same rules as SaveEntriesHandler), so a bad choice cannot leave the lot removed.
        if (req.CashAssetId is Guid newCashId)
        {
            var newCash = await db.Assets.FirstOrDefaultAsync(a => a.Id == newCashId, ct)
                ?? throw new ValidationException("ไม่พบบัญชีเงินสด/เงินฝากที่เลือก");
            if (newCash.Id == old.AssetId || !SaveEntriesHandler.CashCategories.Contains(newCash.Category))
                throw new ValidationException("บัญชีที่เลือกต้องเป็นเงินสด/เงินฝาก/เงินสดค้างพอร์ต");
        }

        var oldCash = (await GoldMapping.CashByTransaction(db, [old.TransactionId], ct)).TryGetValue(old.TransactionId, out var oc) ? oc : (Guid?)null;
        var restore = new GoldPurchaseRequest(old.AssetId, old.PurchaseDate, old.AmountPaid, old.PricePerBaht, old.ExternalRef, old.Note, oldCash);
        await deleteTxn.Handle(old.TransactionId, ct);
        // Deleting a Buy leaves that day's position behind; with no trade left it would be re-read as an opening
        // balance and double-count the lot. The re-add below rewrites the day's position from scratch.
        var stale = await db.Positions.FirstOrDefaultAsync(p => p.AssetId == old.AssetId && p.AsOfDate == old.PurchaseDate, ct);
        if (stale is not null) { db.Positions.Remove(stale); await db.SaveChangesAsync(ct); }
        try
        {
            return await add.Handle(new GoldPurchaseRequest(old.AssetId, old.PurchaseDate, req.AmountPaid, req.PricePerBaht, extRef, req.Note, req.CashAssetId), ct);
        }
        catch
        {
            await add.Handle(restore, CancellationToken.None); // best effort: put the original lot back
            throw;
        }
    }
}

public record GoldSummaryDto(
    decimal TotalPaid, decimal TotalGrams, decimal? AvgPricePerBaht, decimal? MarketPricePerBaht,
    decimal? MarketValue, decimal? Gain, decimal? GainPct, int Count);

public class GetGoldSummaryHandler(IApplicationDbContext db)
{
    // Receipt-based totals (purchases only; an opening balance entered via the Update grid is not included).
    public async Task<GoldSummaryDto> Handle(Guid? assetId, CancellationToken ct)
    {
        var q = db.GoldPurchases.AsQueryable();
        if (assetId is Guid id) q = q.Where(g => g.AssetId == id);
        var rows = await q.Select(g => new { g.AssetId, g.AmountPaid, g.Grams }).ToListAsync(ct);
        var paid = rows.Sum(r => r.AmountPaid);
        var grams = rows.Sum(r => r.Grams);
        if (grams <= 0) return new(paid, grams, null, null, null, null, null, rows.Count);

        var ids = rows.Select(r => r.AssetId).Distinct().ToList();
        var positions = await db.Positions.Where(p => ids.Contains(p.AssetId)).OrderByDescending(p => p.AsOfDate).ToListAsync(ct);
        var latestPrice = positions.GroupBy(p => p.AssetId).ToDictionary(g => g.Key, g => g.First().Price);

        decimal? market = null;
        if (rows.All(r => latestPrice.GetValueOrDefault(r.AssetId) is > 0))
            market = rows.Sum(r => r.Grams * latestPrice[r.AssetId]!.Value);

        var avg = Math.Round(paid / grams * GoldWeight.GramsPerBaht, 2);
        decimal? marketBaht = market is null ? null : Math.Round(market.Value / grams * GoldWeight.GramsPerBaht, 2);
        decimal? gain = market is null ? null : Math.Round(market.Value - paid, 2);
        decimal? pct = gain is null || paid == 0 ? null : Math.Round(gain.Value / paid * 100, 2);
        return new(paid, grams, avg, marketBaht, market is null ? null : Math.Round(market.Value, 2), gain, pct, rows.Count);
    }
}
