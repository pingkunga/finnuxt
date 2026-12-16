using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PortfolioTracker.Application.Common.Exceptions;
using PortfolioTracker.Application.Common.Interfaces;
using PortfolioTracker.Domain.Entities;

namespace PortfolioTracker.Application.Features.Import;

// Long-format CSV, one row per (date, account, asset):
//   date,account,asset,value[,quantity,price,total_cost,category]   (legacy average_cost is still accepted)
public record ImportRequest(string Csv);
public record ImportRowError(int Line, string Message);
public record ImportPreview(
    int Rows, int NewPortfolios, int NewAssets, int NewPositions, int OverwrittenPositions,
    DateOnly? From, DateOnly? To, List<ImportRowError> Errors);
public record ImportResult(int Positions, int PortfoliosCreated, int AssetsCreated);

internal record ParsedRow(
    int Line, DateOnly Date, string Account, string Asset, decimal Value,
    decimal? Quantity, decimal? Price, decimal? TotalCost, AssetCategory? Category);

internal static class CsvParser
{
    private static readonly string[] Dates = ["yyyy-MM-dd", "d/M/yyyy", "dd/MM/yyyy", "yyyy/MM/dd"];

    public static (List<ParsedRow> Rows, List<ImportRowError> Errors) Parse(string csv)
    {
        var rows = new List<ParsedRow>();
        var errors = new List<ImportRowError>();
        var lines = csv.Replace("\r", "").Split('\n');
        if (lines.Length == 0 || string.IsNullOrWhiteSpace(lines[0]))
            throw new ValidationException("ไฟล์ว่างเปล่า");

        var header = SplitLine(lines[0]).Select(h => h.Trim().ToLowerInvariant().Replace(" ", "_")).ToList();
        int Col(params string[] names) => header.FindIndex(h => names.Contains(h));
        int cDate = Col("date", "วันที่"), cAcc = Col("account", "portfolio", "บัญชี");
        int cAsset = Col("asset", "สินทรัพย์"), cVal = Col("value", "market_value", "มูลค่า");
        int cQty = Col("quantity", "qty", "จำนวน"), cPrice = Col("price", "ราคา");
        int cAvg = Col("average_cost", "avg_cost", "ต้นทุนเฉลี่ย"), cCat = Col("category", "ประเภท");
        int cTotal = Col("total_cost", "cost", "ต้นทุนรวม");
        if (cDate < 0 || cAcc < 0 || cAsset < 0 || cVal < 0)
            throw new ValidationException("หัวคอลัมน์ต้องมีอย่างน้อย: date, account, asset, value");

        for (var i = 1; i < lines.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i])) continue;
            var f = SplitLine(lines[i]);
            string Get(int c) => c >= 0 && c < f.Count ? f[c].Trim() : "";
            decimal? Dec(int c) => decimal.TryParse(Get(c).Replace(",", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : null;

            if (!DateOnly.TryParseExact(Get(cDate), Dates, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            { errors.Add(new(i + 1, "วันที่ไม่ถูกต้อง (ใช้ yyyy-MM-dd)")); continue; }
            if (Get(cAcc).Length == 0 || Get(cAsset).Length == 0)
            { errors.Add(new(i + 1, "ขาดชื่อบัญชีหรือสินทรัพย์")); continue; }
            if (Dec(cVal) is not decimal value)
            { errors.Add(new(i + 1, "มูลค่าไม่ใช่ตัวเลข")); continue; }

            AssetCategory? cat = Enum.TryParse<AssetCategory>(Get(cCat), true, out var c2) ? c2 : null;
            // total_cost wins; legacy average_cost is converted to a total (qty x avg).
            var qty = Dec(cQty);
            var total = Dec(cTotal) ?? (qty is decimal q && Dec(cAvg) is decimal a ? Math.Round(q * a, 2, MidpointRounding.AwayFromZero) : null);
            rows.Add(new ParsedRow(i + 1, date, Get(cAcc), Get(cAsset), value, qty, Dec(cPrice), total, cat));
        }
        return (rows, errors);
    }

    // Minimal RFC-4180 splitter: handles quoted fields containing commas.
    private static List<string> SplitLine(string line)
    {
        var res = new List<string>(); var sb = new System.Text.StringBuilder(); var q = false;
        foreach (var ch in line)
        {
            if (ch == '"') q = !q;
            else if (ch == ',' && !q) { res.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(ch);
        }
        res.Add(sb.ToString());
        return res;
    }
}

public class PreviewImportHandler(IApplicationDbContext db)
{
    public async Task<ImportPreview> Handle(ImportRequest req, CancellationToken ct)
    {
        var (rows, errors) = CsvParser.Parse(req.Csv ?? "");
        var portfolios = await db.Portfolios.Select(p => new { p.Id, p.Name }).ToListAsync(ct);
        var assets = await db.Assets.Select(a => new { a.Id, a.PortfolioId, a.Name }).ToListAsync(ct);
        var positions = await db.Positions.Select(p => new { p.AssetId, p.AsOfDate }).ToListAsync(ct);

        var pNames = portfolios.ToDictionary(p => p.Name, p => p.Id);
        var aKeys = assets.Where(a => portfolios.Any(p => p.Id == a.PortfolioId))
            .ToDictionary(a => (a.PortfolioId, a.Name), a => a.Id);
        var existing = positions.Select(p => (p.AssetId, p.AsOfDate)).ToHashSet();

        var newP = rows.Select(r => r.Account).Distinct().Count(n => !pNames.ContainsKey(n));
        var newA = 0; var over = 0;
        foreach (var g in rows.GroupBy(r => (r.Account, r.Asset)))
        {
            var known = pNames.TryGetValue(g.Key.Account, out var pid) && aKeys.TryGetValue((pid, g.Key.Asset), out var aid);
            if (!known) { newA++; continue; }
            aKeys.TryGetValue((pNames[g.Key.Account], g.Key.Asset), out var id);
            over += g.Select(r => r.Date).Distinct().Count(d => existing.Contains((id, d)));
        }
        var distinct = rows.Select(r => (r.Account, r.Asset, r.Date)).Distinct().Count();
        return new ImportPreview(rows.Count, newP, newA, distinct - over, over,
            rows.Count == 0 ? null : rows.Min(r => r.Date), rows.Count == 0 ? null : rows.Max(r => r.Date), errors);
    }
}

public class CommitImportHandler(IApplicationDbContext db, ICurrentUserService current)
{
    public async Task<ImportResult> Handle(ImportRequest req, CancellationToken ct)
    {
        var (rows, errors) = CsvParser.Parse(req.Csv ?? "");
        if (errors.Count > 0) throw new ValidationException($"มี {errors.Count} แถวที่ผิดพลาด — แก้ไขก่อนนำเข้า (บรรทัด {errors[0].Line}: {errors[0].Message})");
        if (rows.Count == 0) throw new ValidationException("ไม่มีข้อมูลให้นำเข้า");

        var userId = current.UserId!.Value;
        var portfolios = await db.Portfolios.ToDictionaryAsync(p => p.Name, ct);
        var assets = (await db.Assets.ToListAsync(ct)).ToDictionary(a => (a.PortfolioId, a.Name));
        var positions = (await db.Positions.ToListAsync(ct)).ToDictionary(p => (p.AssetId, p.AsOfDate));
        var txns = (await db.Transactions.Where(t => t.Type == TransactionType.Adjust).ToListAsync(ct))
            .Where(t => t.AssetId != null).ToDictionary(t => (t.AssetId!.Value, t.TxnDate));

        int newP = 0, newA = 0, written = 0;
        // Oldest first so any later carry-forward reading sees history in order.
        foreach (var r in rows.OrderBy(r => r.Date))
        {
            if (!portfolios.TryGetValue(r.Account, out var pf))
            {
                pf = new Portfolio { Id = Guid.CreateVersion7(), UserId = userId, Name = r.Account, Type = PortfolioType.Other, CreatedAt = DateTimeOffset.UtcNow };
                db.Portfolios.Add(pf); portfolios[r.Account] = pf; newP++;
            }
            if (!assets.TryGetValue((pf.Id, r.Asset), out var asset))
            {
                asset = new Asset { Id = Guid.CreateVersion7(), PortfolioId = pf.Id, UserId = userId, Name = r.Asset, Category = r.Category ?? AssetCategory.Deposit, CreatedAt = DateTimeOffset.UtcNow };
                db.Assets.Add(asset); assets[(pf.Id, r.Asset)] = asset; newA++;
            }
            var key = (asset.Id, r.Date);
            if (!positions.TryGetValue(key, out var pos))
            {
                pos = new Position { Id = Guid.CreateVersion7(), AssetId = asset.Id, UserId = userId, AsOfDate = r.Date, CreatedAt = DateTimeOffset.UtcNow };
                db.Positions.Add(pos); positions[key] = pos;
            }
            pos.MarketValue = r.Value; pos.Quantity = r.Quantity; pos.Price = r.Price; pos.TotalCost = r.TotalCost; pos.CalcTotalCost = r.TotalCost;
            pos.AverageCost = r.Quantity is > 0 && r.TotalCost is { } tcv ? Math.Round(tcv / r.Quantity.Value, 6, MidpointRounding.AwayFromZero) : null;
            pos.IsCostManual = false; pos.ManualTotalCost = null;

            if (!txns.TryGetValue(key, out var txn))
            {
                txn = new Transaction { Id = Guid.CreateVersion7(), PortfolioId = pf.Id, UserId = userId, AssetId = asset.Id, TxnDate = r.Date, Type = TransactionType.Adjust, CreatedAt = DateTimeOffset.UtcNow };
                db.Transactions.Add(txn); txns[key] = txn;
            }
            txn.Amount = r.Value; txn.UpdatedAt = DateTimeOffset.UtcNow;
            txn.Meta = JsonSerializer.Serialize(new { source = "csv_import", approximate = true });
            written++;
        }
        // Single SaveChanges: the whole import is one DB transaction (all or nothing), idempotent on re-run.
        await db.SaveChangesAsync(ct);
        return new ImportResult(written, newP, newA);
    }
}
