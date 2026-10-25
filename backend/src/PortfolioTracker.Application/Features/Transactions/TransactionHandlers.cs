using Microsoft.EntityFrameworkCore;
using PortfolioTracker.Application.Common.Exceptions;
using PortfolioTracker.Application.Common.Interfaces;
using PortfolioTracker.Domain.Entities;

namespace PortfolioTracker.Application.Features.Transactions;

public record HistoryEntry(
    Guid TransactionId, DateOnly Date, string Type, decimal Amount, string? Note,
    decimal? Quantity, decimal? Price, decimal? MarketValue, decimal? Change);

public record DeleteTransactionResponse(int LaterEntries);

public class GetAssetHistoryHandler(IApplicationDbContext db)
{
    public async Task<List<HistoryEntry>> Handle(Guid assetId, CancellationToken ct)
    {
        if (!await db.Assets.AnyAsync(a => a.Id == assetId, ct)) throw new NotFoundException("Asset not found.");
        var txns = await db.Transactions.Where(t => t.AssetId == assetId)
            .OrderBy(t => t.TxnDate).ThenBy(t => t.CreatedAt).ToListAsync(ct);
        var positions = (await db.Positions.Where(p => p.AssetId == assetId).ToListAsync(ct))
            .ToDictionary(p => p.AsOfDate);

        decimal? prev = null;
        var list = new List<HistoryEntry>();
        foreach (var t in txns)
        {
            positions.TryGetValue(t.TxnDate, out var pos);
            var mv = pos?.MarketValue ?? (t.Type == TransactionType.Adjust ? t.Amount : (decimal?)null);
            list.Add(new HistoryEntry(t.Id, t.TxnDate, t.Type.ToString(), t.Amount, t.Note,
                pos?.Quantity, pos?.Price, mv, mv - prev));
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
        var later = 0;
        if (t.AssetId is Guid assetId)
        {
            later = await db.Positions.CountAsync(p => p.AssetId == assetId && p.AsOfDate > t.TxnDate, ct);
            if (t.Type == TransactionType.Adjust)
            {
                var pos = await db.Positions.FirstOrDefaultAsync(p => p.AssetId == assetId && p.AsOfDate == t.TxnDate, ct);
                if (pos is not null) db.Positions.Remove(pos);
            }
        }
        db.Transactions.Remove(t);
        await db.SaveChangesAsync(ct);
        return new DeleteTransactionResponse(later);
    }
}
