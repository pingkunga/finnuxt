using Microsoft.EntityFrameworkCore;
using PortfolioTracker.Application.Common;
using PortfolioTracker.Application.Common.Exceptions;
using PortfolioTracker.Application.Common.Interfaces;
using PortfolioTracker.Domain.Entities;

namespace PortfolioTracker.Application.Features.Transactions;

public record HistoryEntry(
    Guid TransactionId, DateOnly Date, string Type, decimal Amount, string? Note,
    decimal? Quantity, decimal? Price, decimal? MarketValue, decimal? Change, decimal? MarketPrice = null,
    decimal? Fee = null, decimal? RealizedGain = null, List<LotAllocation>? Lots = null);

public record DeleteTransactionResponse(int LaterEntries);

public class GetAssetHistoryHandler(IApplicationDbContext db)
{
    public async Task<List<HistoryEntry>> Handle(Guid assetId, CancellationToken ct)
    {
        var asset = await db.Assets.FirstOrDefaultAsync(a => a.Id == assetId, ct)
            ?? throw new NotFoundException("Asset not found.");
        var txns = await db.Transactions.Where(t => t.AssetId == assetId)
            .OrderBy(t => t.TxnDate).ThenBy(t => t.CreatedAt).ToListAsync(ct);
        var positions = (await db.Positions.Where(p => p.AssetId == assetId).ToListAsync(ct))
            .ToDictionary(p => p.AsOfDate);

        // price_history has no user column: it is read only via this user's own asset ticker.
        var prices = new List<PriceHistory>();
        var ticker = asset.Ticker?.Trim().ToUpperInvariant();
        if (!string.IsNullOrEmpty(ticker) && txns.Count > 0)
        {
            var lo = txns.Min(t => t.TxnDate).AddDays(-PriceLookup.MaxLookbackDays);
            var hi = txns.Max(t => t.TxnDate);
            prices = await db.PriceHistory
                .Where(p => p.Symbol == ticker && p.Currency == PriceLookup.Currency && p.PriceDate >= lo && p.PriceDate <= hi)
                .OrderBy(p => p.PriceDate).ToListAsync(ct);
        }
        decimal? MarketPriceOn(DateOnly d) => PriceLookup.CloseOn(prices, d);

        decimal? prev = null;
        var list = new List<HistoryEntry>();
        foreach (var t in txns)
        {
            if (t.Type is TransactionType.Buy or TransactionType.Sell)
            {
                // Trade rows show the trade itself; the same-day Adjust row carries the value snapshot.
                list.Add(new HistoryEntry(t.Id, t.TxnDate, t.Type.ToString(), t.Amount, t.Note,
                    t.Quantity, t.Price, null, null, MarketPriceOn(t.TxnDate), t.Fee, t.RealizedGain,
                    t.Type == TransactionType.Sell ? LotMath.ReadAllocations(t.Meta) : null));
                continue;
            }
            positions.TryGetValue(t.TxnDate, out var pos);
            var mv = pos?.MarketValue ?? (t.Type == TransactionType.Adjust ? t.Amount : (decimal?)null);
            list.Add(new HistoryEntry(t.Id, t.TxnDate, t.Type.ToString(), t.Amount, t.Note,
                pos?.Quantity, pos?.Price, mv, mv - prev, MarketPriceOn(t.TxnDate)));
            if (mv is not null) prev = mv;
        }
        list.Reverse(); // newest first
        return list;
    }
}

public class DeleteTransactionHandler(IApplicationDbContext db)
{
    // No automatic cascade to later positions (PRD §3.3): we only report how many later entries exist.
    public async Task<DeleteTransactionResponse> Handle(Guid id, CancellationToken ct)
    {
        var t = await db.Transactions.FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundException("Transaction not found.");

        // A trade and its cash leg (Withdraw/Deposit) live and die together: deleting either deletes the trade,
        // which then reverses the cash balance below.
        List<Transaction> cashLegs = [];
        if (t.TransferGroupId is Guid gid)
        {
            var group = await db.Transactions.Where(x => x.TransferGroupId == gid).ToListAsync(ct);
            var trade = group.FirstOrDefault(x => x.Type is TransactionType.Buy or TransactionType.Sell);
            if (trade is not null)
            {
                if (trade.Id != t.Id) return await Handle(trade.Id, ct);
                cashLegs = group.Where(x => x.Type is TransactionType.Withdraw or TransactionType.Deposit).ToList();
            }
        }
        var later = 0;
        if (t.AssetId is Guid assetId)
        {
            if (t.Type == TransactionType.Buy)
            {
                // A Buy is a lot: refuse while a later Sell has consumed part of it.
                var sells = await db.Transactions.Where(x => x.AssetId == assetId && x.Type == TransactionType.Sell).ToListAsync(ct);
                if (sells.Any(s => LotMath.ReadAllocations(s.Meta).Any(a => a.LotTxnId == t.Id)))
                    throw new ValidationException("ลบรายการซื้อนี้ไม่ได้ เพราะมีรายการขายตัด lot นี้อยู่ ลบรายการขายก่อน");
            }
            later = await db.Positions.CountAsync(p => p.AssetId == assetId && p.AsOfDate > t.TxnDate, ct);
            if (cashLegs.Count > 0)
            {
                // The cash is given back below, so the trade's own effect must go too: drop that day's position and its Adjust
                // snapshot (carry-forward then falls back to the previous position). Otherwise cash and asset are both counted.
                var dayPos = await db.Positions.FirstOrDefaultAsync(p => p.AssetId == assetId && p.AsOfDate == t.TxnDate, ct);
                if (dayPos is not null) db.Positions.Remove(dayPos);
                var dayAdjust = await db.Transactions.FirstOrDefaultAsync(
                    x => x.AssetId == assetId && x.TxnDate == t.TxnDate && x.Type == TransactionType.Adjust, ct);
                if (dayAdjust is not null) db.Transactions.Remove(dayAdjust);
            }
            if (t.Type == TransactionType.Adjust)
            {
                var pos = await db.Positions.FirstOrDefaultAsync(p => p.AssetId == assetId && p.AsOfDate == t.TxnDate, ct);
                if (pos is not null) db.Positions.Remove(pos);
            }
        }
        foreach (var leg in cashLegs)
        {
            // Undo the leg on that day's cash position only; later positions are not recalculated (same rule as above).
            if (leg.AssetId is Guid cashId)
            {
                var pos = await db.Positions.FirstOrDefaultAsync(p => p.AssetId == cashId && p.AsOfDate == leg.TxnDate, ct);
                if (pos is not null) pos.MarketValue += leg.Type == TransactionType.Withdraw ? leg.Amount : -leg.Amount;
                later += await db.Positions.CountAsync(p => p.AssetId == cashId && p.AsOfDate > leg.TxnDate, ct);
            }
            db.Transactions.Remove(leg);
        }
        db.Transactions.Remove(t);
        await db.SaveChangesAsync(ct);
        return new DeleteTransactionResponse(later);
    }
}
