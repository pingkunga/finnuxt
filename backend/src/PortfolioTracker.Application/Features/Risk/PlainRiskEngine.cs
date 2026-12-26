using PortfolioTracker.Application.Common.Finance;

namespace PortfolioTracker.Application.Features.Risk;

// The hand-written C# implementation (no third-party maths library).
public class PlainRiskEngine : IRiskEngine
{
    public string Name => "plain";

    public Task<EngineResult> Compute(double[,] returns, double[] weights, double alpha, CancellationToken ct)
    {
        var cov = PortfolioRiskMath.Covariance(returns);
        var rc = PortfolioRiskMath.RiskContributions(cov, weights);
        var port = PortfolioRiskMath.PortfolioReturns(returns, weights);
        var (var, es) = RiskMath.HistoricalVarEs(port, alpha);
        return Task.FromResult(new EngineResult(
            PortfolioRiskMath.AnnualVols(cov), PortfolioRiskMath.PortfolioAnnualVol(cov, weights),
            rc, PortfolioRiskMath.EffectiveBets(rc), var, es, RiskMath.ErcWeights(cov)));
    }
}
