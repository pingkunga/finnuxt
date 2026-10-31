using Microsoft.EntityFrameworkCore;
using PortfolioTracker.Application.Common.Exceptions;
using PortfolioTracker.Application.Common.Interfaces;
using PortfolioTracker.Domain.Entities;

namespace PortfolioTracker.Application.Features.Assets;

public record AssetRequest(
    Guid PortfolioId, string Name, string? Ticker, AssetCategory Category, AssetUnit Unit = AssetUnit.THB,
    decimal? YieldRatePct = null, DateOnly? MaturityDate = null, string? Notes = null, bool IsActive = true);

public record AssetResponse(
    Guid Id, Guid PortfolioId, string Name, string? Ticker, string Category, string Unit,
    decimal? YieldRatePct, DateOnly? MaturityDate, string? Notes, bool IsActive);

internal static partial class AssetMap
{
    [System.Text.RegularExpressions.GeneratedRegex(@"^[A-Z0-9.^=\-]{1,20}$")]
    private static partial System.Text.RegularExpressions.Regex TickerPattern();

    // Yahoo symbol, e.g. PTT.BK or ^SET.BK. Empty = no ticker.
    public static string? NormalizeTicker(string? raw)
    {
        var t = raw?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(t)) return null;
        if (!TickerPattern().IsMatch(t)) throw new ValidationException("สัญลักษณ์ Yahoo ไม่ถูกต้อง เช่น PTT.BK");
        return t;
    }

    public static AssetResponse ToResponse(Asset a) => new(a.Id, a.PortfolioId, a.Name, a.Ticker,
        a.Category.ToString(), a.Unit.ToString(), a.YieldRatePct, a.MaturityDate, a.Notes, a.IsActive);
}

public class ListAssetsHandler(IApplicationDbContext db)
{
    public async Task<List<AssetResponse>> Handle(Guid? portfolioId, CancellationToken ct)
    {
        var q = db.Assets.AsQueryable();
        if (portfolioId is not null) q = q.Where(a => a.PortfolioId == portfolioId);
        var items = await q.OrderBy(a => a.Name).ToListAsync(ct);
        return items.Select(AssetMap.ToResponse).ToList();
    }
}

public class CreateAssetHandler(IApplicationDbContext db, ICurrentUserService current)
{
    public async Task<AssetResponse> Handle(AssetRequest r, CancellationToken ct)
    {
        var name = r.Name?.Trim() ?? "";
        if (name.Length == 0) throw new ValidationException("กรุณากรอกชื่อสินทรัพย์");
        if (!await db.Portfolios.AnyAsync(p => p.Id == r.PortfolioId, ct))
            throw new NotFoundException("Portfolio not found.");
        if (await db.Assets.AnyAsync(a => a.PortfolioId == r.PortfolioId && a.Name == name, ct))
            throw new DuplicateNameException($"มีสินทรัพย์ชื่อ '{name}' ในบัญชีนี้แล้ว");
        var a = new Asset
        {
            Id = Guid.CreateVersion7(), PortfolioId = r.PortfolioId, UserId = current.UserId!.Value,
            Name = name, Ticker = AssetMap.NormalizeTicker(r.Ticker), Category = r.Category, Unit = r.Unit,
            YieldRatePct = r.YieldRatePct, MaturityDate = r.MaturityDate, Notes = r.Notes,
            IsActive = r.IsActive, CreatedAt = DateTimeOffset.UtcNow
        };
        db.Assets.Add(a);
        await db.SaveChangesAsync(ct);
        return AssetMap.ToResponse(a);
    }
}

public class UpdateAssetHandler(IApplicationDbContext db)
{
    public async Task<AssetResponse> Handle(Guid id, AssetRequest r, CancellationToken ct)
    {
        var a = await db.Assets.FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundException("Asset not found.");
        var name = r.Name?.Trim() ?? "";
        if (name.Length == 0) throw new ValidationException("กรุณากรอกชื่อสินทรัพย์");
        if (await db.Assets.AnyAsync(x => x.PortfolioId == a.PortfolioId && x.Name == name && x.Id != id, ct))
            throw new DuplicateNameException($"มีสินทรัพย์ชื่อ '{name}' ในบัญชีนี้แล้ว");
        // PortfolioId is not editable: transactions carry a copy of it.
        a.Name = name; a.Ticker = AssetMap.NormalizeTicker(r.Ticker); a.Category = r.Category; a.Unit = r.Unit;
        a.YieldRatePct = r.YieldRatePct; a.MaturityDate = r.MaturityDate; a.Notes = r.Notes; a.IsActive = r.IsActive;
        await db.SaveChangesAsync(ct);
        return AssetMap.ToResponse(a);
    }
}

public class DeleteAssetHandler(IApplicationDbContext db)
{
    public async Task Handle(Guid id, CancellationToken ct)
    {
        var a = await db.Assets.FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundException("Asset not found.");
        db.Assets.Remove(a);
        await db.SaveChangesAsync(ct);
    }
}
