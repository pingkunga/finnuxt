namespace PortfolioTracker.Application.Common.Finance;

// Weight rules for the walk-forward study. Literal port of backend_py/quant_py/strategies.py (parity-tested against golden values
// exported from it, train window only). Each rule takes a T x n block of simple daily returns known at the decision date (no future
// rows) and returns long-only weights that sum to 1 with every weight <= cap. Weights are ratios, so double is the right type.
//
// Every algorithm is fixed-iteration or closed-form on purpose so the two implementations agree:
//  - CapWeights: water-filling (clip, hand the excess to the uncapped names pro rata, repeat)
//  - MinVariance: FISTA on cov / mean(diag), fixed step 1 / trace, fixed iteration count, projection onto {0 <= w <= cap, sum w = 1}
//    by 60-step bisection
// MaxFistaResidual: null = unchecked (research/parity runs). The app sets it when the universe is the user's own: FISTA's step 1 / trace
// is only guaranteed safe when trace >= 2 * lambda_max, so after the fixed iterations the projected-gradient residual must be small.
public sealed record StrategyParams(int FistaIterations = 5000, int SkipDays = 21, double TiltStrength = 0.5, double? MaxFistaResidual = null);

public static class Strategies
{
    public static readonly string[] Names = { "equal", "inverse_vol", "erc", "min_variance", "momentum_tilt" };

    public static double[] Weights(string strategy, double[,] block, double cap, StrategyParams? p = null)
    {
        p ??= new StrategyParams();
        return strategy switch
        {
            "equal" => Equal(block, cap),
            "inverse_vol" => InverseVol(block, cap),
            "erc" => Erc(block, cap),
            "min_variance" => MinVariance(block, cap, p.FistaIterations, p.MaxFistaResidual),
            "momentum_tilt" => MomentumTilt(block, cap, p.SkipDays, p.TiltStrength),
            _ => throw new ArgumentException($"unknown strategy '{strategy}'", nameof(strategy)),
        };
    }

    // Cap each weight at `cap`, handing the excess to the uncapped names in proportion to their weight. Sums to 1.
    public static double[] CapWeights(IReadOnlyList<double> input, double cap)
    {
        var n = input.Count;
        if (cap * n < 1.0 - 1e-12) throw new ArgumentException("max_weight too small for the number of names");
        var total = input.Sum();
        var w = input.Select(v => v / total).ToArray();
        for (var iter = 0; iter < n + 1; iter++)
        {
            var over = new bool[n];
            var any = false;
            var excess = 0.0;
            for (var i = 0; i < n; i++)
                if (w[i] > cap + 1e-15) { over[i] = true; any = true; excess += w[i] - cap; }
            if (!any) return w;
            for (var i = 0; i < n; i++) if (over[i]) w[i] = cap;
            var free = new bool[n];
            var freeSum = 0.0;
            var anyFree = false;
            for (var i = 0; i < n; i++)
                if (!over[i] && w[i] < cap - 1e-15) { free[i] = true; anyFree = true; freeSum += w[i]; }
            if (!anyFree)
            {
                var s = w.Sum();
                return w.Select(v => v / s).ToArray();
            }
            for (var i = 0; i < n; i++) if (free[i]) w[i] += excess * w[i] / freeSum;
        }
        var sum = w.Sum();
        return w.Select(v => v / sum).ToArray();
    }

    // Euclidean projection of v onto {w : 0 <= w <= cap, sum w = 1} (bisection on the shift, 60 steps).
    static double[] ProjectCappedSimplex(double[] v, double cap)
    {
        double lo = v.Min() - cap, hi = v.Max();
        for (var k = 0; k < 60; k++)
        {
            var mid = 0.5 * (lo + hi);
            var s = 0.0;
            foreach (var x in v) s += Math.Clamp(x - mid, 0.0, cap);
            if (s > 1.0) lo = mid; else hi = mid;
        }
        var shift = 0.5 * (lo + hi);
        return v.Select(x => Math.Clamp(x - shift, 0.0, cap)).ToArray();
    }

    public static double[] Equal(double[,] block, double cap)
    {
        var n = block.GetLength(1);
        return CapWeights(Enumerable.Repeat(1.0 / n, n).ToArray(), cap);
    }

    public static double[] InverseVol(double[,] block, double cap)
    {
        var cov = PortfolioRiskMath.Covariance(block);
        var n = cov.GetLength(0);
        for (var i = 0; i < n; i++)
            if (!(cov[i, i] > 0.0) || !double.IsFinite(cov[i, i])) throw new ArgumentException("a stock has zero or undefined variance in the window");
        return CapWeights(Enumerable.Range(0, n).Select(i => 1.0 / Math.Sqrt(cov[i, i])).ToArray(), cap);
    }

    public static double[] Erc(double[,] block, double cap) =>
        CapWeights(RiskMath.ErcWeights(PortfolioRiskMath.Covariance(block)), cap);

    // FISTA with a fixed step 1 / trace(sigma) on f(w) = w' sigma w (gradient 2 sigma w), sigma scaled to mean(diag) = 1.
    public static double[] MinVariance(double[,] block, double cap, int iterations = 5000, double? maxResidual = null)
    {
        var sigma = PortfolioRiskMath.Covariance(block);
        var n = sigma.GetLength(0);
        var scale = Enumerable.Range(0, n).Average(i => sigma[i, i]);
        double trace = 0;
        for (var i = 0; i < n; i++) for (var j = 0; j < n; j++) sigma[i, j] /= scale;
        for (var i = 0; i < n; i++) trace += sigma[i, i];
        var step = 1.0 / trace;
        var x = Enumerable.Repeat(1.0 / n, n).ToArray();
        var y = (double[])x.Clone();
        var t = 1.0;
        var arg = new double[n];
        for (var it = 0; it < iterations; it++)
        {
            for (var i = 0; i < n; i++)
            {
                var row = 0.0;
                for (var j = 0; j < n; j++) row += sigma[i, j] * y[j];
                arg[i] = y[i] - step * (2.0 * row);
            }
            var xNew = ProjectCappedSimplex(arg, cap);
            var tNew = 0.5 * (1.0 + Math.Sqrt(1.0 + 4.0 * t * t));
            var mom = (t - 1.0) / tNew;
            for (var i = 0; i < n; i++) y[i] = xNew[i] + mom * (xNew[i] - x[i]);
            x = xNew;
            t = tNew;
        }
        if (maxResidual is { } tol)
        {
            // Fixed point of the projected gradient step: x = P(x - step * grad f(x)). The residual is 0 at the optimum.
            for (var i = 0; i < n; i++)
            {
                var row = 0.0;
                for (var j = 0; j < n; j++) row += sigma[i, j] * x[j];
                arg[i] = x[i] - step * (2.0 * row);
            }
            var proj = ProjectCappedSimplex(arg, cap);
            var residual = 0.0;
            for (var i = 0; i < n; i++) residual = Math.Max(residual, Math.Abs(x[i] - proj[i]));
            if (!(residual <= tol)) throw new InvalidOperationException($"min-variance did not converge (residual {residual:E2})");
        }
        return x;
    }

    // ERC weights multiplied by 1 + s * (2 * rank_pct - 1); rank_pct in [0,1] ranks the 12-1 month return (compounded over the
    // window EXCLUDING the last `skipDays` returns). Ties keep input order (stable ranking, same as numpy's stable argsort).
    // Uses past returns as well as covariance, so it is NOT a covariance-only (risk-based) rule.
    public static double[] MomentumTilt(double[,] block, double cap, int skipDays = 21, double tiltStrength = 0.5)
    {
        int t = block.GetLength(0), n = block.GetLength(1);
        var baseW = RiskMath.ErcWeights(PortfolioRiskMath.Covariance(block));
        var mom = new double[n];
        for (var j = 0; j < n; j++)
        {
            var prod = 1.0;
            for (var i = 0; i < t - skipDays; i++) prod *= 1.0 + block[i, j];
            mom[j] = prod - 1.0;
        }
        var order = new int[n];
        var sorted = Enumerable.Range(0, n).OrderBy(j => mom[j]).ToArray();   // LINQ OrderBy is stable
        for (var rank = 0; rank < n; rank++) order[sorted[rank]] = rank;
        var denom = Math.Max(n - 1, 1);
        var tilted = new double[n];
        for (var j = 0; j < n; j++) tilted[j] = baseW[j] * (1.0 + tiltStrength * (2.0 * ((double)order[j] / denom) - 1.0));
        return CapWeights(tilted, cap);
    }
}
