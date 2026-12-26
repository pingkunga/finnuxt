using MathNet.Numerics.LinearAlgebra;
using MathNet.Numerics.Optimization;
using MathNet.Numerics.Statistics;

namespace PortfolioTracker.QuantRef;

// Same contracts as Application.Common.Finance.RiskMath (and backend_py/quant_py/methods.py), built on MathNet.Numerics.
public static class MathNetRisk
{
    // Order-statistic definition: k = ceil(round(n*(1-alpha), 9)); VaR = -r_(k); ES = -mean of the k worst.
    public static (double Var, double Es) HistoricalVarEs(IReadOnlyList<double> returns, double alpha = 0.95)
    {
        if (returns.Count < 1 || returns.Any(r => !double.IsFinite(r)))
            throw new ArgumentException("returns must be non-empty and finite", nameof(returns));
        if (!(alpha > 0.0 && alpha < 1.0))
            throw new ArgumentOutOfRangeException(nameof(alpha), "alpha must be in (0, 1)");

        var data = returns.ToArray();
        var k = Math.Max(1, (int)Math.Ceiling(Math.Round(data.Length * (1.0 - alpha), 9)));
        var kth = Statistics.OrderStatistic(data, k);                 // 1-based k-th smallest
        var worst = data.Where(r => r <= kth).Order().Take(k);
        return (-kth, -worst.Mean());
    }

    // ERC via MathNet's BFGS on the unconstrained form x = exp(y):  f(y) = 0.5 x'Σx - (1/n) Σ y_i, grad_i = x_i (Σx)_i - 1/n.
    public static double[] ErcWeights(double[,] cov)
    {
        var n = cov.GetLength(0);
        if (n < 1 || cov.GetLength(1) != n) throw new ArgumentException("cov must be square", nameof(cov));
        var sigma = Matrix<double>.Build.DenseOfArray(cov);
        sigma /= sigma.Diagonal().Sum() / n;                          // scale-invariant: weights do not depend on the scale of cov
        if (!sigma.IsSymmetric()) throw new ArgumentException("cov must be symmetric", nameof(cov));
        try { _ = sigma.Cholesky(); }
        catch (ArgumentException e) { throw new ArgumentException("cov must be positive definite", nameof(cov), e); }

        var obj = ObjectiveFunction.Gradient(
            y =>
            {
                var x = y.PointwiseExp();
                return 0.5 * x.DotProduct(sigma * x) - y.Sum() / n;
            },
            y =>
            {
                var x = y.PointwiseExp();
                return (sigma * x).PointwiseMultiply(x) - Vector<double>.Build.Dense(n, 1.0 / n);
            });

        var y0 = Vector<double>.Build.Dense(n, i => Math.Log(1.0 / Math.Sqrt(sigma[i, i]) / Math.Sqrt(n)));
        var result = new BfgsMinimizer(1e-14, 1e-14, 1e-14, 2000).FindMinimum(obj, y0);
        var xs = result.MinimizingPoint.PointwiseExp();
        return (xs / xs.Sum()).ToArray();
    }
}
