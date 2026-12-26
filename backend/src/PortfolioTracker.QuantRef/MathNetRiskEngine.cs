using MathNet.Numerics.LinearAlgebra;
using MathNet.Numerics.Statistics;
using PortfolioTracker.Application.Common.Finance;
using PortfolioTracker.Application.Features.Risk;

namespace PortfolioTracker.QuantRef;

// "C# + library" engine: covariance, volatility, portfolio maths via MathNet.Numerics matrices and statistics.
public class MathNetRiskEngine : IRiskEngine
{
    public string Name => "mathnet";

    public Task<EngineResult> Compute(double[,] returns, double[] weights, double alpha, CancellationToken ct)
    {
        var x = Matrix<double>.Build.DenseOfArray(returns);
        var t = x.RowCount; var n = x.ColumnCount;
        // sample covariance (ddof = 1) = Xc'Xc / (T - 1)
        var centred = x.Clone();
        for (var j = 0; j < n; j++) centred.SetColumn(j, centred.Column(j) - x.Column(j).Mean());
        var cov = centred.TransposeThisAndMultiply(centred) / (t - 1);

        var w = Vector<double>.Build.DenseOfArray(weights);
        var sigmaW = cov * w;
        var variance = w.DotProduct(sigmaW);
        var rc = w.PointwiseMultiply(sigmaW) / variance;
        var vols = Enumerable.Range(0, n).Select(j => x.Column(j).StandardDeviation() * Math.Sqrt(PortfolioRiskMath.TradingDays)).ToArray();
        var port = (x * w).ToArray();
        var (var, es) = MathNetRisk.HistoricalVarEs(port, alpha);

        return Task.FromResult(new EngineResult(
            vols, Math.Sqrt(variance * PortfolioRiskMath.TradingDays), rc.ToArray(), 1.0 / rc.PointwiseMultiply(rc).Sum(),
            var, es, MathNetRisk.ErcWeights(cov.ToArray())));
    }
}
