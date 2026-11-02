using Microsoft.EntityFrameworkCore;
using PortfolioTracker.Application.Common;
using PortfolioTracker.Application.Common.Exceptions;
using PortfolioTracker.Application.Common.Interfaces;
using PortfolioTracker.Domain.Entities;

namespace PortfolioTracker.Application.Features.Lots;

public record LotDto(Guid? TransactionId, DateOnly Date, int Year, decimal Quantity, decimal Remaining, decimal UnitCost, bool IsOpening);
public record LotsResponse(Guid AssetId, decimal Held, decimal AverageCost, List<LotDto> Lots);

public class GetLotsHandler(IApplicationDbContext db)
{
    // Remaining lots (oldest first) of one of the caller's own assets. Lots are derived from Buy rows.
    public async Task<LotsResponse> Handle(Guid assetId, CancellationToken ct)
    {
        var asset = await db.Assets.FirstOrDefaultAsync(a => a.Id == assetId, ct)
            ?? throw new NotFoundException("Asset not found.");
        var trades = await db.Transactions
            .Where(t => t.AssetId == assetId && (t.Type == TransactionType.Buy || t.Type == TransactionType.Sell))
            .ToListAsync(ct);
        var lots = LotMath.BuildLots(trades, await db.Positions.Where(p => p.AssetId == assetId).ToListAsync(ct));
        var open = lots.Where(l => l.Remaining > 0).ToList();
        return new LotsResponse(asset.Id, LotMath.Held(open), LotMath.AverageCost(open),
            open.Select(l => new LotDto(l.TxnId, l.Date, l.Date.Year, l.Quantity, l.Remaining, l.UnitCost, l.TxnId is null)).ToList());
    }
}
