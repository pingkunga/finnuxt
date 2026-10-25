using Microsoft.EntityFrameworkCore;
using PortfolioTracker.Application.Common.Exceptions;
using PortfolioTracker.Application.Common.Interfaces;
using PortfolioTracker.Domain.Entities;

namespace PortfolioTracker.Application.Features.Portfolios;

public record PortfolioRequest(string Name, PortfolioType Type, int SortOrder = 0, bool IsActive = true);
public record PortfolioResponse(Guid Id, string Name, string Type, int SortOrder, bool IsActive, int AssetCount);

internal static class PortfolioMap
{
    public static PortfolioResponse ToResponse(Portfolio p, int assetCount) =>
        new(p.Id, p.Name, p.Type.ToString(), p.SortOrder, p.IsActive, assetCount);
}

public class ListPortfoliosHandler(IApplicationDbContext db)
{
    public async Task<List<PortfolioResponse>> Handle(CancellationToken ct)
    {
        var counts = await db.Assets.GroupBy(a => a.PortfolioId)
            .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var items = await db.Portfolios.OrderBy(p => p.SortOrder).ThenBy(p => p.Name).ToListAsync(ct);
        return items.Select(p => PortfolioMap.ToResponse(p, counts.GetValueOrDefault(p.Id))).ToList();
    }
}

public class CreatePortfolioHandler(IApplicationDbContext db, ICurrentUserService current)
{
    public async Task<PortfolioResponse> Handle(PortfolioRequest r, CancellationToken ct)
    {
        var name = r.Name?.Trim() ?? "";
        if (name.Length == 0) throw new ValidationException("กรุณากรอกชื่อบัญชี");
        if (await db.Portfolios.AnyAsync(p => p.Name == name, ct))
            throw new DuplicateNameException($"มีบัญชีชื่อ '{name}' อยู่แล้ว");
        var p = new Portfolio
        {
            Id = Guid.CreateVersion7(), UserId = current.UserId!.Value, Name = name,
            Type = r.Type, SortOrder = r.SortOrder, IsActive = r.IsActive, CreatedAt = DateTimeOffset.UtcNow
        };
        db.Portfolios.Add(p);
        await db.SaveChangesAsync(ct);
        return PortfolioMap.ToResponse(p, 0);
    }
}

public class UpdatePortfolioHandler(IApplicationDbContext db)
{
    public async Task<PortfolioResponse> Handle(Guid id, PortfolioRequest r, CancellationToken ct)
    {
        var p = await db.Portfolios.FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundException("Portfolio not found.");
        var name = r.Name?.Trim() ?? "";
        if (name.Length == 0) throw new ValidationException("กรุณากรอกชื่อบัญชี");
        if (await db.Portfolios.AnyAsync(x => x.Name == name && x.Id != id, ct))
            throw new DuplicateNameException($"มีบัญชีชื่อ '{name}' อยู่แล้ว");
        p.Name = name; p.Type = r.Type; p.SortOrder = r.SortOrder; p.IsActive = r.IsActive;
        await db.SaveChangesAsync(ct);
        return PortfolioMap.ToResponse(p, await db.Assets.CountAsync(a => a.PortfolioId == id, ct));
    }
}

public class DeletePortfolioHandler(IApplicationDbContext db)
{
    // Hard delete; the DB cascades to assets, transactions and positions.
    public async Task Handle(Guid id, CancellationToken ct)
    {
        var p = await db.Portfolios.FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw new NotFoundException("Portfolio not found.");
        db.Portfolios.Remove(p);
        await db.SaveChangesAsync(ct);
    }
}
