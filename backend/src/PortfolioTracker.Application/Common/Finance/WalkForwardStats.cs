namespace PortfolioTracker.Application.Common.Finance;

// Performance statistics for a walk-forward result. Port of backend_py/quant_py/stats.py (summarize, calendar-year returns, cap
// breaches, risk_contribution, tracking_error) and of research.risk_contribution_table. Pinned conventions: simple daily returns,
// 252 days/year, sample std (ddof = 1), Sharpe on the per-period excess return (annual risk-free / 252). All values are fractions
// (ratios of a unitless index); callers convert to percent for display. No money amounts appear here.
public sealed record PerformanceSummary(
    int Days, double FinalNav, double Cagr, double AnnVol, double Sharpe, double MaxDrawdown, double Var95Daily, double Es95Daily,
    double WorstCalendarYear, double? TurnoverPerYear);

public sealed record CalendarYear(int Year, double Return, int Days);

public sealed record CapBreaches(IReadOnlyList<int> BreachYears, int NBreach, int NYears, IReadOnlyList<int> PartialYears);

public sealed record RiskContributionRow(string Symbol, double Weight, double RiskContribution);

public static class WalkForwardStats
{
    public const int Days = 252;
    public const int PartialYearDays = 200;     // a calendar year with fewer trading days is reported as partial, never dropped

    // nav_t / nav_{t-1} - 1; the first day's return is nav_0 - 1 (so it includes the entry cost), as in the Python engine.
    public static double[] DailyReturns(IReadOnlyList<double> nav)
    {
        var r = new double[nav.Count];
        for (var i = 0; i < r.Length; i++) r[i] = i == 0 ? nav[0] - 1.0 : nav[i] / nav[i - 1] - 1.0;
        return r;
    }

    public static PerformanceSummary Summarize(IReadOnlyList<DateOnly> dates, IReadOnlyList<double> r, IReadOnlyList<double>? turnover = null,
                                               double rfAnnual = 0.0, double alpha = 0.95)
    {
        var n = r.Count;
        if (n < 2) throw new ArgumentException("need at least 2 daily returns", nameof(r));
        var wealth = new double[n];
        double w = 1.0, peak = double.NegativeInfinity, mdd = 0.0, sum = 0.0;
        for (var i = 0; i < n; i++)
        {
            w *= 1.0 + r[i];
            wealth[i] = w;
            peak = Math.Max(peak, w);                      // cummax of the wealth series itself (no leading 1.0), as in Python
            mdd = Math.Min(mdd, w / peak - 1.0);
            sum += r[i];
        }
        var mean = sum / n;
        double ss = 0.0;
        for (var i = 0; i < n; i++) ss += (r[i] - mean) * (r[i] - mean);
        var std = Math.Sqrt(ss / (n - 1));
        var years = n / (double)Days;
        var (var95, es95) = RiskMath.HistoricalVarEs(r, alpha);
        var cal = CalendarYearReturns(dates, r);
        return new PerformanceSummary(
            n, wealth[^1], Math.Pow(wealth[^1], 1.0 / years) - 1.0, std * Math.Sqrt(Days),
            (mean - rfAnnual / Days) / std * Math.Sqrt(Days), mdd, var95, es95, cal.Min(y => y.Return),
            turnover is null ? null : turnover.Sum() / years);
    }

    public static List<CalendarYear> CalendarYearReturns(IReadOnlyList<DateOnly> dates, IReadOnlyList<double> r)
    {
        var years = new SortedDictionary<int, (double Prod, int Days)>();
        for (var i = 0; i < r.Count; i++)
        {
            var cur = years.TryGetValue(dates[i].Year, out var have) ? have : (Prod: 1.0, Days: 0);
            years[dates[i].Year] = (cur.Prod * (1.0 + r[i]), cur.Days + 1);
        }
        return years.Select(kv => new CalendarYear(kv.Key, kv.Value.Prod - 1.0, kv.Value.Days)).ToList();
    }

    // Years whose calendar-year return is <= -cap. Partial years (< 200 trading days) are listed separately.
    public static CapBreaches CountCapBreaches(IReadOnlyList<CalendarYear> years, double cap = 0.25)
    {
        var hit = years.Where(y => y.Return <= -cap).Select(y => y.Year).ToList();
        return new CapBreaches(hit, hit.Count, years.Count, years.Where(y => y.Days < PartialYearDays).Select(y => y.Year).ToList());
    }

    // Annualised std of the daily active return a - b over the dates both series share (both indexed by their own dates).
    public static double TrackingError(IReadOnlyList<DateOnly> datesA, IReadOnlyList<double> a, IReadOnlyList<DateOnly> datesB, IReadOnlyList<double> b)
    {
        var bByDate = new Dictionary<DateOnly, double>();
        for (var i = 0; i < datesB.Count; i++) bByDate[datesB[i]] = b[i];
        var d = new List<double>();
        for (var i = 0; i < datesA.Count; i++)
            if (bByDate.TryGetValue(datesA[i], out var x)) d.Add(a[i] - x);
        if (d.Count < 2) throw new ArgumentException("fewer than 2 common dates");
        var mean = d.Average();
        var ss = d.Sum(v => (v - mean) * (v - mean));
        return Math.Sqrt(ss / (d.Count - 1)) * Math.Sqrt(Days);
    }

    // Index of the deepest drawdown of the NAV path (first occurrence of the minimum), drawdown measured against the running NAV peak.
    public static int DeepestDrawdownIndex(IReadOnlyList<double> nav)
    {
        double peak = double.NegativeInfinity, min = 0.0;
        var at = 0;
        for (var i = 0; i < nav.Count; i++)
        {
            peak = Math.Max(peak, nav[i]);
            var dd = nav[i] / peak - 1.0;
            if (dd < min) { min = dd; at = i; }
        }
        return at;
    }

    // Weights (as held at the close of live day `dayIndex`) versus risk contribution w_i (Sigma w)_i / (w' Sigma w), Sigma = sample
    // covariance of the `window` returns ending that date (the same window a strategy with that lookback uses). Names with no full
    // window or zero weight get 0.
    public static List<RiskContributionRow> RiskContributionAt(PriceTable prices, WalkForwardResult res, int dayIndex, int window = 252)
    {
        var rets = WalkForward.SimpleReturns(prices.Px);
        var retDates = prices.Dates.Skip(1).ToArray();
        var i = Array.IndexOf(retDates, res.Dates[dayIndex]);
        if (i < 0 || i - window + 1 < 0) throw new ArgumentException("not enough history before that date for the covariance window");
        var held = res.Held[dayIndex];
        var ok = new List<int>();
        for (var j = 0; j < held.Length; j++)
        {
            var finite = true;
            for (var k = i - window + 1; k <= i; k++) if (!double.IsFinite(rets[k, j])) { finite = false; break; }
            if (finite && held[j] > 0) ok.Add(j);
        }
        var rc = new double[held.Length];
        if (ok.Count >= 2)
        {
            var block = new double[window, ok.Count];
            for (var k = 0; k < window; k++)
                for (var c = 0; c < ok.Count; c++) block[k, c] = rets[i - window + 1 + k, ok[c]];
            var sum = ok.Sum(j => held[j]);
            var w = ok.Select(j => held[j] / sum).ToArray();
            var contrib = PortfolioRiskMath.RiskContributions(PortfolioRiskMath.Covariance(block), w);
            for (var c = 0; c < ok.Count; c++) rc[ok[c]] = contrib[c];
        }
        return held.Select((w, j) => new RiskContributionRow(res.Symbols[j], w, rc[j])).ToList();
    }
}
