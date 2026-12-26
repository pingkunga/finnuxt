namespace PortfolioTracker.Application.Common.Finance;

// Descriptive risk measures on a T x N matrix of simple daily returns. Same conventions as backend_py/quant_py/metrics.py:
// sample covariance (ddof = 1), annualisation 252, fixed weights rebalanced daily. Rates only -> double.
public static class PortfolioRiskMath
{
    public const double TradingDays = 252.0;

    public static double[,] Covariance(double[,] returns)
    {
        int t = returns.GetLength(0), n = returns.GetLength(1);
        if (t < 2) throw new ArgumentException("need at least 2 observations", nameof(returns));
        var mean = new double[n];
        for (var j = 0; j < n; j++) { for (var i = 0; i < t; i++) mean[j] += returns[i, j]; mean[j] /= t; }
        var cov = new double[n, n];
        for (var a = 0; a < n; a++)
            for (var b = a; b < n; b++)
            {
                double s = 0;
                for (var i = 0; i < t; i++) s += (returns[i, a] - mean[a]) * (returns[i, b] - mean[b]);
                cov[a, b] = cov[b, a] = s / (t - 1);
            }
        return cov;
    }

    public static double[] AnnualVols(double[,] cov)
    {
        var n = cov.GetLength(0);
        return Enumerable.Range(0, n).Select(i => Math.Sqrt(cov[i, i] * TradingDays)).ToArray();
    }

    public static double PortfolioAnnualVol(double[,] cov, IReadOnlyList<double> w)
    {
        var n = w.Count; double s = 0;
        for (var i = 0; i < n; i++) for (var j = 0; j < n; j++) s += w[i] * cov[i, j] * w[j];
        return Math.Sqrt(s * TradingDays);
    }

    // w_i * (Σw)_i / (w'Σw); sums to 1.
    public static double[] RiskContributions(double[,] cov, IReadOnlyList<double> w)
    {
        var n = w.Count; var marginal = new double[n]; double total = 0;
        for (var i = 0; i < n; i++) { for (var j = 0; j < n; j++) marginal[i] += cov[i, j] * w[j]; total += w[i] * marginal[i]; }
        return Enumerable.Range(0, n).Select(i => w[i] * marginal[i] / total).ToArray();
    }

    // 1 / Σ c_i²
    public static double EffectiveBets(IReadOnlyList<double> contributions) => 1.0 / contributions.Sum(c => c * c);

    public static double[] PortfolioReturns(double[,] returns, IReadOnlyList<double> w)
    {
        int t = returns.GetLength(0), n = returns.GetLength(1);
        var r = new double[t];
        for (var i = 0; i < t; i++) { double s = 0; for (var j = 0; j < n; j++) s += returns[i, j] * w[j]; r[i] = s; }
        return r;
    }

    // Drawdown of the compounded wealth curve (starting at 1) after each return; values <= 0.
    public static double[] DrawdownSeries(IReadOnlyList<double> r)
    {
        var dd = new double[r.Count]; double wealth = 1, peak = 1;
        for (var i = 0; i < r.Count; i++) { wealth *= 1 + r[i]; peak = Math.Max(peak, wealth); dd[i] = wealth / peak - 1; }
        return dd;
    }

    public static double MaxDrawdown(IReadOnlyList<double> r) => r.Count == 0 ? 0 : DrawdownSeries(r).Min();

    // Compounded return per calendar year with the number of observations (partial years have fewer days).
    public static IEnumerable<(int Year, double Return, int Days)> CalendarYearReturns(IReadOnlyList<DateOnly> dates, IReadOnlyList<double> r) =>
        Enumerable.Range(0, r.Count).GroupBy(i => dates[i].Year).OrderBy(g => g.Key)
            .Select(g => (g.Key, g.Aggregate(1.0, (acc, i) => acc * (1 + r[i])) - 1, g.Count()));
}
