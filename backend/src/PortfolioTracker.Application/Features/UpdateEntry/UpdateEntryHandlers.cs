using System.Text.Json;
using Microsoft.EntityFrameworkCore;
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
public record EntryRow(
    Guid AssetId, decimal? Quantity, decimal? AverageCost, decimal? Price, decimal? MarketValue, string? Note);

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

        // One SaveChanges = one DB transaction for all valid rows.
        await db.SaveChangesAsync(ct);
        return new SaveEntriesResponse(results.Count(r => r.Ok), results.Count(r => !r.Ok), results);
    }
}
