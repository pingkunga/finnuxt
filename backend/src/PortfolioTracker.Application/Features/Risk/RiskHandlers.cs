using Microsoft.EntityFrameworkCore;
using PortfolioTracker.Application.Common;
using PortfolioTracker.Application.Common.Exceptions;
using PortfolioTracker.Application.Common.Finance;
using PortfolioTracker.Application.Common.Interfaces;
using PortfolioTracker.Application.Features.Dashboard;
using PortfolioTracker.Domain.Entities;

namespace PortfolioTracker.Application.Features.Risk;

// Optional server-side cap on the last price date the risk page may use (config key Risk:MaxPriceDate, yyyy-MM-dd).
// Leave unset for normal use; set it on a research/demo deployment so results never include data after the training window.
public class RiskOptions
{
    public string? MaxPriceDate { get; set; }
    public DateOnly? Limit => DateOnly.TryParse(MaxPriceDate, out var d) ? d : null;
}

public record RiskQuery(DateOnly? From, DateOnly? To, DateOnly? WeightsAsOf, string? Engine, IReadOnlyList<string>? Tickers = null, DateOnly? MaxDate = null);

// Percent units for display; no money amounts are ever returned.
public record RiskAsset(string Ticker, double WeightPct, double RiskContributionPct, double EqualWeightRiskContributionPct,
    double AnnVolPct, double ErcWeightPct);
public record RiskSummary(double AnnVolPct, double MaxDrawdownPct, double VarPct, double EsPct, double EffectiveBets);
public record EngineSummary(string Name, bool Available, double? AnnVolPct, double? VarPct, double? EsPct, double? EffectiveBets,
    string? Message);
// Largest absolute difference between two engines' outputs, in percentage points.
public record EnginePair(string A, string B, double MaxAbsDiffRiskContributionPct, double MaxAbsDiffErcWeightPct);
public record DrawdownPoint(DateOnly Date, double HoldingsPct, double EqualWeightPct);
public record YearReturn(int Year, double ReturnPct, int Days);
public record ExcludedAsset(string Ticker, string Reason);
public record RiskResponse(
    DateOnly? From, DateOnly? To, DateOnly? WeightsAsOf, DateOnly? DataLimit, int Days, string Engine, double Alpha,
    List<RiskAsset> Assets, List<ExcludedAsset> Excluded, RiskSummary? Holdings, RiskSummary? EqualWeight,
    List<DrawdownPoint> Drawdown, List<YearReturn> Years, List<EngineSummary> Engines, List<string> Universe, DateOnly? DefaultCutoff, List<EnginePair> Pairs);

public class GetRiskHandler(IApplicationDbContext db, IEnumerable<IRiskEngine> engines, RiskOptions options)
{
    const double Alpha = 0.95;
    const double MinCoverage = 0.95;      // an asset needs prices on >= 95% of the window's dates, else it is excluded
    const int MinObservations = 30;
    const int HolidayRuleMinSymbols = 5;  // "every symbol flat" only identifies a filled non-trading day with enough symbols

    public async Task<RiskResponse> Handle(RiskQuery q, CancellationToken ct)
    {
        var engineName = (q.Engine ?? "plain").ToLowerInvariant();
        var engineList = engines.ToList();
        var selected = engineList.FirstOrDefault(e => e.Name == engineName)
            ?? throw new ValidationException($"Unknown engine '{q.Engine}'.");

        // Holdings: the user's active stock assets with a ticker (user filter applies to Assets/Positions automatically).
        var assets = await db.Assets.Where(a => a.IsActive && a.Category == AssetCategory.StockPort && a.Ticker != null).ToListAsync(ct);
        var byAsset = await NetWorthMath.Load(db, assets.Select(a => a.Id), ct);
        var weightsAsOf = q.WeightsAsOf ?? byAsset.Values.SelectMany(l => l).Select(p => (DateOnly?)p.AsOfDate).Max();
        if (weightsAsOf is null) return Empty(null, null, null, engineName, null, null, q.MaxDate);

        var value = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in assets)
        {
            var mv = byAsset.GetValueOrDefault(a.Id)?.LastOrDefault(p => p.AsOfDate <= weightsAsOf)?.MarketValue ?? 0m;
            if (mv > 0) value[a.Ticker!] = value.GetValueOrDefault(a.Ticker!) + mv;   // same ticker in two portfolios: summed
        }
        // All stocks the user holds at that date (for the picker); an optional subset narrows the analysis, weights renormalise.
        var universe = value.Keys.OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToList();
        if (q.Tickers is { Count: > 0 })
        {
            var want = q.Tickers.Select(t => t.Trim()).Where(t => t.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var unknown = want.Where(t => !value.ContainsKey(t)).ToList();
            if (unknown.Count > 0) throw new ValidationException($"Not a current holding: {string.Join(", ", unknown)}.");
            foreach (var t in value.Keys.Where(t => !want.Contains(t)).ToList()) value.Remove(t);
        }
        if (value.Count < 2) return Empty(null, null, weightsAsOf, engineName, null, universe, q.MaxDate);
        var tickers = value.Keys.ToList();

        // Price window. Public market data, reached only through the tickers of the caller's own assets.
        var prices = db.PriceHistory.Where(p => tickers.Contains(p.Symbol) && p.Currency == PriceLookup.Currency && p.AdjClose != null);
        var latest = await prices.MaxAsync(p => (DateOnly?)p.PriceDate, ct);
        if (latest is null) return Empty(null, null, weightsAsOf, engineName, null, universe, q.MaxDate);
        // Data cut-off: the caller's value, else the server default (Risk:MaxPriceDate, optional). No price after it is read.
        var limit = q.MaxDate ?? options.Limit;
        var to = q.To ?? latest.Value;
        if (limit is not null && to > limit) to = limit.Value;
        var from = q.From ?? to.AddYears(-3);
        if (from >= to) throw new ValidationException("'from' must be before 'to'.");
        var rows = await prices.Where(p => p.PriceDate >= from && p.PriceDate <= to)
            .Select(p => new { p.Symbol, p.PriceDate, Price = p.AdjClose!.Value }).ToListAsync(ct);

        var series = tickers.ToDictionary(t => t, t => rows.Where(r => string.Equals(r.Symbol, t, StringComparison.OrdinalIgnoreCase))
            .ToDictionary(r => r.PriceDate, r => (double)r.Price), StringComparer.OrdinalIgnoreCase);
        var allDates = rows.Select(r => r.PriceDate).Distinct().OrderBy(d => d).ToList();

        // Coverage filter: drop assets that don't have prices for (almost) the whole window.
        var excluded = new List<ExcludedAsset>();
        var included = new List<string>();
        foreach (var t in tickers.OrderBy(t => t))
        {
            var coverage = allDates.Count == 0 ? 0 : (double)series[t].Count / allDates.Count;
            if (coverage < MinCoverage)
            {
                // One general message for any stock (existing or newly added): which dates its prices cover vs the window.
                var firstPx = series[t].Count == 0 ? (DateOnly?)null : series[t].Keys.Min();
                excluded.Add(new ExcludedAsset(t, firstPx is null
                    ? "no prices in the selected window"
                    : $"price history does not cover the selected window (first price {firstPx:yyyy-MM-dd}, covers {coverage:P0})"));
            }
            else included.Add(t);
        }
        if (included.Count < 2) return Empty(from, to, weightsAsOf, engineName, excluded, universe, q.MaxDate);

        var dates = DropFilledDays(allDates, included, series);
        var (retDates, matrix, kept) = BuildReturns(dates, included, series);
        // Anything that still lacks complete returns is dropped as well.
        if (matrix.GetLength(0) < MinObservations) return Empty(from, to, weightsAsOf, engineName, excluded, universe, q.MaxDate);

        var wRaw = kept.Select(t => (double)value[t]).ToArray();
        var w = wRaw.Select(v => v / wRaw.Sum()).ToArray();
        var eq = Enumerable.Repeat(1.0 / kept.Count, kept.Count).ToArray();

        // Every engine gets the very same matrix and weights.
        var summaries = new List<EngineSummary>();
        EngineResult? plain = null, chosenH = null, chosenE = null;
        var results = new Dictionary<string, EngineResult>();
        foreach (var e in engineList)
        {
            try
            {
                var res = await e.Compute(matrix, w, Alpha, ct);
                results[e.Name] = res;
                if (e.Name == "plain") plain = res;
                if (e == selected) { chosenH = res; chosenE = await e.Compute(matrix, eq, Alpha, ct); }
                summaries.Add(new EngineSummary(e.Name, true, Pct(res.PortfolioAnnVol), Pct(res.Var), Pct(res.Es), res.EffectiveBets, null));
            }
            catch (EngineUnavailableException ex) when (e != selected)
            {
                summaries.Add(new EngineSummary(e.Name, false, null, null, null, null, ex.Message));
            }
        }
        if (chosenH is null || chosenE is null) throw new EngineUnavailableException($"Engine '{engineName}' is not available.");
        // Pairwise differences between every two available engines (same matrix, same weights).
        var pairs = new List<EnginePair>();
        var ready = engineList.Where(e => results.ContainsKey(e.Name)).Select(e => e.Name).ToList();
        for (var i = 0; i < ready.Count; i++)
            for (var j = i + 1; j < ready.Count; j++)
            {
                var x = results[ready[i]]; var y = results[ready[j]];
                pairs.Add(new EnginePair(ready[i], ready[j],
                    x.RiskContribution.Zip(y.RiskContribution, (m, n) => Math.Abs(m - n) * 100).Max(),
                    x.ErcWeights.Zip(y.ErcWeights, (m, n) => Math.Abs(m - n) * 100).Max()));
            }

        var rEq = PortfolioRiskMath.PortfolioReturns(matrix, eq);
        var rH = PortfolioRiskMath.PortfolioReturns(matrix, w);
        var ddH = PortfolioRiskMath.DrawdownSeries(rH);
        var ddE = PortfolioRiskMath.DrawdownSeries(rEq);

        var outAssets = kept.Select((t, i) => new RiskAsset(t, Pct(w[i]), Pct(chosenH.RiskContribution[i]), Pct(chosenE.RiskContribution[i]),
            Pct(chosenH.AnnVol[i]), Pct(chosenH.ErcWeights[i]))).OrderByDescending(a => a.WeightPct).ToList();

        return new RiskResponse(retDates[0], retDates[^1], weightsAsOf, limit, retDates.Count, engineName, Alpha, outAssets, excluded,
            new RiskSummary(Pct(chosenH.PortfolioAnnVol), Pct(ddH.Min()), Pct(chosenH.Var), Pct(chosenH.Es), chosenH.EffectiveBets),
            new RiskSummary(Pct(chosenE.PortfolioAnnVol), Pct(ddE.Min()), Pct(chosenE.Var), Pct(chosenE.Es), chosenE.EffectiveBets),
            retDates.Select((d, i) => new DrawdownPoint(d, Pct(ddH[i]), Pct(ddE[i]))).ToList(),
            PortfolioRiskMath.CalendarYearReturns(retDates, rH).Select(y => new YearReturn(y.Year, Pct(y.Return), y.Days)).ToList(),
            summaries, universe, options.Limit, pairs);
    }

    static double Pct(double v) => Math.Round(v * 100, 4);

    RiskResponse Empty(DateOnly? from, DateOnly? to, DateOnly? weightsAsOf, string engine, List<ExcludedAsset>? excluded = null, List<string>? universe = null, DateOnly? maxDate = null) =>
        new(from, to, weightsAsOf, maxDate ?? options.Limit, 0, engine, Alpha, [], excluded ?? [], null, null, [], [], [], universe ?? [], options.Limit, []);

    // A date on which every symbol that has a price is unchanged versus the previous row is a filled non-trading day.
    // Only applied with enough symbols (with 1-2 stocks "all flat" would delete genuine days).
    static List<DateOnly> DropFilledDays(List<DateOnly> dates, List<string> symbols, Dictionary<string, Dictionary<DateOnly, double>> px)
    {
        if (symbols.Count < HolidayRuleMinSymbols) return dates;
        var keep = new List<DateOnly> { dates[0] };
        for (var i = 1; i < dates.Count; i++)
        {
            int moved = 0, observed = 0;
            foreach (var s in symbols)
                if (px[s].TryGetValue(dates[i], out var p1) && px[s].TryGetValue(dates[i - 1], out var p0))
                { observed++; if (p1 != p0) moved++; }
            if (observed > 0 && moved == 0) continue;
            keep.Add(dates[i]);
        }
        return keep;
    }

    // Simple returns between consecutive remaining rows; keep rows where every symbol has both prices (complete cases).
    static (List<DateOnly> Dates, double[,] Matrix, List<string> Kept) BuildReturns(
        List<DateOnly> dates, List<string> symbols, Dictionary<string, Dictionary<DateOnly, double>> px)
    {
        var usable = new List<int>();
        for (var i = 1; i < dates.Count; i++)
            if (symbols.All(s => px[s].ContainsKey(dates[i]) && px[s].ContainsKey(dates[i - 1]))) usable.Add(i);
        var m = new double[usable.Count, symbols.Count];
        for (var r = 0; r < usable.Count; r++)
            for (var c = 0; c < symbols.Count; c++)
                m[r, c] = px[symbols[c]][dates[usable[r]]] / px[symbols[c]][dates[usable[r] - 1]] - 1;
        return (usable.Select(i => dates[i]).ToList(), m, symbols);
    }
}
