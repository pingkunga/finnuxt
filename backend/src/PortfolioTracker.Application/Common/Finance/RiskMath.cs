namespace PortfolioTracker.Application.Common.Finance;

// Hand-written risk maths (no third-party library). Rates and ratios only, so double is the right type
// (money amounts stay decimal elsewhere). Definitions are pinned to match backend_py/quant_py/methods.py exactly:
//  - inputs are simple daily returns, no annualisation here
//  - historical VaR/ES use the order-statistic definition, no interpolation
public static class RiskMath
{
    // k = ceil(n * (1 - alpha)); VaR = -r_(k); ES = -mean(r_(1..k)) with r sorted ascending. Both returned as positive loss fractions.
    // 1 - 0.95 is 0.05000000000000004, so n * (1 - alpha) is rounded to 9 decimals before ceil (else n = 100 would give k = 6).
    public static (double Var, double Es) HistoricalVarEs(IReadOnlyList<double> returns, double alpha = 0.95)
    {
        if (returns.Count < 1 || returns.Any(r => !double.IsFinite(r)))
            throw new ArgumentException("returns must be non-empty and finite", nameof(returns));
        if (!(alpha > 0.0 && alpha < 1.0))
            throw new ArgumentOutOfRangeException(nameof(alpha), "alpha must be in (0, 1)");

        var sorted = returns.OrderBy(r => r).ToArray();
        var k = Math.Max(1, (int)Math.Ceiling(Math.Round(sorted.Length * (1.0 - alpha), 9)));
        return (-sorted[k - 1], -sorted.Take(k).Average());
    }

    // Equal-risk-contribution weights, long-only, fully invested: w_i * (cov w)_i equal for every i.
    // Newton's method (with backtracking) on f(x) = 0.5 x'Σx - (1/n) Σ ln x_i over x > 0:
    //   grad = Σx - 1/(n x)      (zero  <=>  x_i (Σx)_i = 1/n for all i)
    //   hess = Σ + diag(1/(n x_i²))   (positive definite -> f strictly convex -> unique minimiser)
    // Return x / sum(x). Throws ArgumentException when cov is not square/symmetric/positive definite.
    public static double[] ErcWeights(double[,] cov, double tol = 1e-10, int maxIter = 10_000)
    {
        var n = cov.GetLength(0);
        if (n < 1 || cov.GetLength(1) != n) throw new ArgumentException("cov must be square", nameof(cov));
        for (var i = 0; i < n; i++)
            for (var j = 0; j < n; j++)
            {
                if (!double.IsFinite(cov[i, j])) throw new ArgumentException("cov must be finite", nameof(cov));
                if (Math.Abs(cov[i, j] - cov[j, i]) > 1e-12 + 1e-9 * Math.Abs(cov[j, i]))
                    throw new ArgumentException("cov must be symmetric", nameof(cov));
            }
        if (!TryCholesky(cov, n, out _)) throw new ArgumentException("cov must be positive definite", nameof(cov));

        // The ERC weights do not change if cov is multiplied by a positive constant, but the absolute gradient tolerance
        // does depend on the scale (daily covariances are ~1e-4 and never reach 1e-10). Solve on cov / mean(diag) instead.
        var scale = Enumerable.Range(0, n).Average(i => cov[i, i]);
        var raw = cov;
        cov = new double[n, n];
        for (var i = 0; i < n; i++) for (var j = 0; j < n; j++) cov[i, j] = raw[i, j] / scale;

        double F(double[] x)
        {
            double quad = 0, logs = 0;
            for (var i = 0; i < n; i++)
            {
                var row = 0.0;
                for (var j = 0; j < n; j++) row += cov[i, j] * x[j];
                quad += x[i] * row;
                logs += Math.Log(x[i]);
            }
            return 0.5 * quad - logs / n;
        }

        var x0 = new double[n];
        for (var i = 0; i < n; i++) x0[i] = 1.0 / Math.Sqrt(cov[i, i]) / Math.Sqrt(n); // inverse-vol start
        var xs = x0;

        for (var it = 0; it < maxIter; it++)
        {
            var g = new double[n];
            for (var i = 0; i < n; i++)
            {
                var row = 0.0;
                for (var j = 0; j < n; j++) row += cov[i, j] * xs[j];
                g[i] = row - 1.0 / (n * xs[i]);
            }
            if (g.Max(Math.Abs) < tol)
            {
                var sum = xs.Sum();
                return xs.Select(v => v / sum).ToArray();
            }

            var h = new double[n, n];
            for (var i = 0; i < n; i++)
                for (var j = 0; j < n; j++) h[i, j] = cov[i, j] + (i == j ? 1.0 / (n * xs[i] * xs[i]) : 0.0);
            var step = SolveSpd(h, g.Select(v => -v).ToArray(), n);

            double t = 1.0, fx = F(xs), slope = 0.0;
            for (var i = 0; i < n; i++) slope += g[i] * step[i];
            while (true)
            {
                var trial = new double[n];
                var positive = true;
                for (var i = 0; i < n; i++) { trial[i] = xs[i] + t * step[i]; if (trial[i] <= 0) positive = false; }
                if (positive && F(trial) <= fx + 1e-4 * t * slope + 1e-12) { xs = trial; break; }
                t *= 0.5;
                if (t < 1e-16) throw new InvalidOperationException("line search failed");
            }
        }
        throw new InvalidOperationException("ERC did not converge");
    }

    // Lower-triangular Cholesky factor; false when the matrix is not positive definite.
    static bool TryCholesky(double[,] a, int n, out double[,] l)
    {
        l = new double[n, n];
        for (var i = 0; i < n; i++)
            for (var j = 0; j <= i; j++)
            {
                var s = a[i, j];
                for (var k = 0; k < j; k++) s -= l[i, k] * l[j, k];
                if (i == j)
                {
                    if (s <= 0.0) return false;
                    l[i, i] = Math.Sqrt(s);
                }
                else l[i, j] = s / l[j, j];
            }
        return true;
    }

    // Solve A x = b for symmetric positive definite A via Cholesky (forward then back substitution).
    static double[] SolveSpd(double[,] a, double[] b, int n)
    {
        if (!TryCholesky(a, n, out var l)) throw new InvalidOperationException("matrix not positive definite");
        var y = new double[n];
        for (var i = 0; i < n; i++)
        {
            var s = b[i];
            for (var k = 0; k < i; k++) s -= l[i, k] * y[k];
            y[i] = s / l[i, i];
        }
        var x = new double[n];
        for (var i = n - 1; i >= 0; i--)
        {
            var s = y[i];
            for (var k = i + 1; k < n; k++) s -= l[k, i] * x[k];
            x[i] = s / l[i, i];
        }
        return x;
    }
}
