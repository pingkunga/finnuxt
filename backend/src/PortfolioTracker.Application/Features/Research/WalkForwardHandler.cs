using Microsoft.EntityFrameworkCore;
using PortfolioTracker.Application.Common;
using PortfolioTracker.Application.Common.Exceptions;
using PortfolioTracker.Application.Common.Finance;
using PortfolioTracker.Application.Common.Interfaces;
using PortfolioTracker.Application.Features.Dashboard;
using PortfolioTracker.Application.Features.Risk;
using PortfolioTracker.Domain.Entities;

namespace PortfolioTracker.Application.Features.Research;

// GET /api/research/walkforward: the same walk-forward study as backend_py (parity-tested), run on the caller's CURRENT holdings.
// Read-only, exploratory: it is NOT the locked train/test result of the bootcamp report. Only percentages and a unitless index that starts
// at 1.0 are returned (no THB amount). The universe is the caller's own held tickers; the client sends no symbol, and every engine setting
// comes from ResearchOptions (so a client cannot change lag, cost, cap or limits).
public record WalkForwardQuery(DateOnly? From, DateOnly? To, DateOnly? MaxDate, bool Overlay = false);

public record WfSummary(int Days, double CagrPct, double AnnVolPct, double Sharpe, double MaxDrawdownPct, double Var95DailyPct,
    double Es95DailyPct, double TurnoverPerYear, double WorstCalendarYearPct);
public record WfYear(int Year, double ReturnPct, int Days);
public record WfNavPoint(DateOnly Date, double Nav);
public record WfTrade(DateOnly Date, Dictionary<string, double> WeightPct);
public record WfRun(string Name, string Kind, bool Available, string? Message, WfSummary? Summary, List<WfYear> Years,
    List<int> CapBreachYears, List<int> PartialYears, double? TrackingErrorPct, bool? MddLimitBreached, bool? EsLimitBreached,
    List<WfNavPoint> Nav, List<WfTrade> Trades, List<string> Events);
public record WfRiskRow(string Ticker, double WeightPct, double RiskContributionPct);
public record WfRiskContribution(string Strategy, string When, DateOnly Date, List<WfRiskRow> Rows);
public record WfLimits(double MddLimitPct, double KillDrawdownPct, double Var95DailyPct, double Es95DailyPct, double CalendarYearLossCapPct,
    int CooldownDays, bool MatchesLockedUniverse, string Note);
public record WalkForwardResponse(
    string Status, string? Message, string Label, DateOnly? From, DateOnly? To, DateOnly? DataLimit, bool Overlay, int Lag, double BpsPerSide,
    List<string> Universe, List<ExcludedAsset> Excluded, List<DateOnly> DroppedFilledDays, WfLimits Limits, string BestBaseline,
    List<WfRun> Strategies, List<WfRun> Baselines, List<WfRiskContribution> RiskContribution);

public class GetWalkForwardHandler(IApplicationDbContext db, ResearchOptions o, RiskOptions risk)
{
    const string Label = "Exploratory run on your current holdings and the data in this database. Not the locked train/test result of the research report.";

    public async Task<WalkForwardResponse> Handle(WalkForwardQuery q, CancellationToken ct)
    {
        // Holdings: the user's active stock assets with a ticker (user filter applies to Assets/Positions automatically).
        var assets = await db.Assets.Where(a => a.IsActive && a.Category == AssetCategory.StockPort && a.Ticker != null).ToListAsync(ct);
        var byAsset = await NetWorthMath.Load(db, assets.Select(a => a.Id), ct);
        var asOf = byAsset.Values.SelectMany(l => l).Select(p => (DateOnly?)p.AsOfDate).Max();
        var held = new HashSet<string>(StringComparer.Ordinal);
        if (asOf is not null)
            foreach (var a in assets)
                if ((byAsset.GetValueOrDefault(a.Id)?.LastOrDefault(p => p.AsOfDate <= asOf)?.MarketValue ?? 0m) > 0) held.Add(a.Ticker!);
        var tickers = held.OrderBy(t => t, StringComparer.Ordinal).ToList();
        var limits = Limits(false);
        if (tickers.Count < o.MinNames)
            return Empty("insufficient_holdings", $"need at least {o.MinNames} held stocks with a ticker (have {tickers.Count})", q, tickers, [], [], limits);

        // Data cut-off: caller's value, else the server default (Risk:MaxPriceDate); nothing after it is read.
        var priceRows = db.PriceHistory.Where(p => tickers.Contains(p.Symbol) && p.Currency == PriceLookup.Currency && p.AdjClose != null);
        var latest = await priceRows.MaxAsync(p => (DateOnly?)p.PriceDate, ct);
        if (latest is null) return Empty("no_prices", "no price history for your holdings", q, tickers, [], [], limits);
        var limit = q.MaxDate ?? risk.Limit;
        var to = q.To ?? latest.Value;
        if (limit is not null && to > limit) to = limit.Value;
        if (q.From is { } f0 && f0 >= to) throw new ValidationException("'from' must be before 'to'.");
        var rows = await priceRows.Where(p => p.PriceDate <= to && (q.From == null || p.PriceDate >= q.From))
            .Select(p => new { p.Symbol, p.PriceDate, Price = p.AdjClose!.Value }).ToListAsync(ct);

        var eq = ResearchData.BuildEquityTable(tickers, rows.Select(r => (r.Symbol, r.PriceDate, (double)r.Price)), q.From, o);
        var table = eq.Table;
        var matches = table.Symbols.Length > 0 && table.Symbols.OrderBy(s => s, StringComparer.Ordinal).SequenceEqual(o.LockedUniverse.OrderBy(s => s, StringComparer.Ordinal));
        limits = Limits(matches);
        if (table.Symbols.Length < o.MinNames)
            return Empty("insufficient_universe", $"only {table.Symbols.Length} stocks have enough price history (need {o.MinNames})", q, table.Symbols.ToList(),
                eq.Excluded, eq.DroppedDays, limits, to, limit);
        if (table.Dates.Length < o.Lookback + 2)
            return Empty("insufficient_history", $"need more than {o.Lookback} trading days of prices (have {table.Dates.Length})", q, table.Symbols.ToList(),
                eq.Excluded, eq.DroppedDays, limits, to, limit);

        var baseSyms = new[] { o.BenchmarkSymbol, o.GoldSymbol };    // from config, never from the client (see ResearchOptions)
        var baseRows = await db.PriceHistory.Where(p => baseSyms.Contains(p.Symbol) && p.Currency == PriceLookup.Currency && p.AdjClose != null && p.PriceDate <= to)
            .Select(p => new { p.Symbol, p.PriceDate, Price = p.AdjClose!.Value }).ToListAsync(ct);

        var kill = q.Overlay ? new KillRule(o.KillDrawdown, o.CooldownDays, o.CalendarYearLossCap) : null;
        var opt = new WalkForwardOptions
        {
            Lookback = o.Lookback, MaxWeight = o.MaxWeight, MinNames = o.MinNames, BpsPerSide = o.BpsPerSide, Lag = o.LagDays,
            CashAnnual = o.CashAnnual, Annualization = o.Annualization, Kill = kill, End = table.Dates[^1],
            Params = new StrategyParams(o.FistaIterations, o.SkipDays, o.TiltStrength, o.MaxFistaResidual),
        };

        var results = new Dictionary<string, WalkForwardResult>();
        var failures = new Dictionary<string, string>();
        foreach (var name in Strategies.Names)
        {
            try { results[name] = WalkForward.Run(table, name, opt); }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { failures[name] = ex.Message; }
        }

        // Baselines start at the first execution date of the equal-weight strategy (as in Python), else of any strategy that ran.
        var startRes = results.GetValueOrDefault("equal") ?? results.Values.FirstOrDefault();
        var baselines = new Dictionary<string, WalkForwardResult>();
        var baseFail = new Dictionary<string, string>();
        var legs = BuildLegs(table.Dates, baseRows.Select(r => (r.Symbol, r.PriceDate, (double)r.Price)));
        foreach (var (bname, mix) in o.Baselines)
        {
            if (startRes is null || startRes.Dates.Length == 0) { baseFail[bname] = "no strategy produced a start date"; continue; }
            var problem = mix.Keys.Where(k => legs.Problems.ContainsKey(k)).Select(k => legs.Problems[k]).FirstOrDefault();
            if (problem is not null) { baseFail[bname] = problem; continue; }
            try
            {
                var cols = mix.Keys.ToArray();
                var px = new double[table.Dates.Length, cols.Length];
                for (var i = 0; i < table.Dates.Length; i++)
                    for (var j = 0; j < cols.Length; j++) px[i, j] = legs.Values[cols[j]][i];
                baselines[bname] = WalkForward.RunFixedMix(new PriceTable(table.Dates, cols, px), cols.Select(c => mix[c]).ToArray(),
                    startRes.Dates[0], o.BpsPerSide, end: table.Dates[^1]);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { baseFail[bname] = ex.Message; }
        }

        var best = baselines.GetValueOrDefault(o.BestBaseline);
        var bestRet = best is null ? null : WalkForwardStats.DailyReturns(best.Nav);
        var strategyRuns = Strategies.Names.Select(n => results.TryGetValue(n, out var r)
            ? ToRun(n, "strategy", r, best, bestRet) : Unavailable(n, "strategy", failures[n])).ToList();
        var baselineRuns = o.Baselines.Keys.Select(n => baselines.TryGetValue(n, out var r)
            ? ToRun(n, "baseline", r, best, bestRet) : Unavailable(n, "baseline", baseFail.GetValueOrDefault(n) ?? "unavailable")).ToList();

        var rc = new List<WfRiskContribution>();
        if (results.TryGetValue(o.PrimaryStrategy, out var prim) && prim.Dates.Length > 1)
        {
            var at = new[] { ("start", 0), ("deepest_drawdown", WalkForwardStats.DeepestDrawdownIndex(prim.Nav)) };
            foreach (var (when, idx) in at)
            {
                try
                {
                    var r = WalkForwardStats.RiskContributionAt(table, prim, idx, o.Lookback);
                    rc.Add(new WfRiskContribution(o.PrimaryStrategy, when, prim.Dates[idx],
                        r.Select(x => new WfRiskRow(x.Symbol, Pct(x.Weight), Pct(x.RiskContribution))).OrderByDescending(x => x.WeightPct).ToList()));
                }
                catch (ArgumentException) { /* not enough history before that date for the covariance window: skip */ }
            }
        }

        return new WalkForwardResponse("ok", null, Label, table.Dates[0], table.Dates[^1], limit, q.Overlay, o.LagDays, o.BpsPerSide,
            table.Symbols.ToList(), eq.Excluded, eq.DroppedDays, limits, o.BestBaseline, strategyRuns, baselineRuns, rc);
    }

    WfLimits Limits(bool matches) => new(Pct(o.KillDrawdown), Pct(o.KillDrawdown), Pct(o.Var95DailyLimit), Pct(o.Es95DailyLimit),
        Pct(o.CalendarYearLossCap), o.CooldownDays, matches,
        matches ? "Limits were derived on the locked train window for exactly this universe."
                : "Limits were derived on the locked train window for the 15 locked stocks; for a different universe they are reference values only.");

    // Aligned series for every baseline leg (TDEX.BK, gold from the DB; CASH synthetic) plus the reason a leg is unusable.
    (Dictionary<string, double[]> Values, Dictionary<string, string> Problems) BuildLegs(DateOnly[] dates, IEnumerable<(string Symbol, DateOnly Date, double Price)> rows)
    {
        var list = rows.ToList();
        var values = new Dictionary<string, double[]>();
        var problems = new Dictionary<string, string>();
        foreach (var sym in new[] { o.BenchmarkSymbol, o.GoldSymbol })
        {
            var (v, p) = ResearchData.AlignCarryForward(dates, list.Where(r => r.Symbol == sym).Select(r => (r.Date, r.Price)), sym, o.MaxBaselineStaleDays);
            values[sym] = v;
            if (p is not null) problems[sym] = p;
        }
        values[ResearchOptions.Cash] = WalkForward.CashSeries(dates.Length, o.CashAnnual, o.Annualization);
        return (values, problems);
    }

    WfRun ToRun(string name, string kind, WalkForwardResult r, WalkForwardResult? best, double[]? bestRet)
    {
        if (r.Dates.Length < 2) return Unavailable(name, kind, "too few live days");
        var ret = WalkForwardStats.DailyReturns(r.Nav);
        var s = WalkForwardStats.Summarize(r.Dates, ret, r.Turnover, o.RiskFreeAnnual, o.VarEsAlpha);
        var cal = WalkForwardStats.CalendarYearReturns(r.Dates, ret);
        var br = WalkForwardStats.CountCapBreaches(cal, o.CalendarYearLossCap);
        double? te = best is null || bestRet is null ? null : Pct(WalkForwardStats.TrackingError(r.Dates, ret, best.Dates, bestRet));
        var trades = kind == "strategy"
            ? r.Weights.Select(w => new WfTrade(w.Date, r.Symbols.Select((sym, j) => (sym, v: Pct(w.Weights[j]))).Where(x => x.v > 0).ToDictionary(x => x.sym, x => x.v))).ToList()
            : [];
        return new WfRun(name, kind, true, null,
            new WfSummary(s.Days, Pct(s.Cagr), Pct(s.AnnVol), Math.Round(s.Sharpe, 4), Pct(s.MaxDrawdown), Pct(s.Var95Daily), Pct(s.Es95Daily),
                Math.Round(s.TurnoverPerYear ?? 0, 4), Pct(s.WorstCalendarYear)),
            cal.Select(y => new WfYear(y.Year, Pct(y.Return), y.Days)).ToList(), br.BreachYears.ToList(), br.PartialYears.ToList(), te,
            -s.MaxDrawdown > o.KillDrawdown, s.Es95Daily > o.Es95DailyLimit,
            r.Dates.Select((d, i) => new WfNavPoint(d, Math.Round(r.Nav[i], 6))).ToList(), trades, r.Events);
    }

    static WfRun Unavailable(string name, string kind, string why) =>
        new(name, kind, false, why, null, [], [], [], null, null, null, [], [], []);

    WalkForwardResponse Empty(string status, string message, WalkForwardQuery q, List<string> universe, List<ExcludedAsset> excluded,
        List<DateOnly> dropped, WfLimits limits, DateOnly? to = null, DateOnly? limit = null) =>
        new(status, message, Label, q.From, to, limit ?? q.MaxDate ?? risk.Limit, q.Overlay, o.LagDays, o.BpsPerSide, universe, excluded, dropped, limits,
            o.BestBaseline, [], [], []);

    static double Pct(double v) => Math.Round(v * 100, 4);
}
