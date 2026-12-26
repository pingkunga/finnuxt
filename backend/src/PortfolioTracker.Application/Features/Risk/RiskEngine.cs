namespace PortfolioTracker.Application.Features.Risk;

// What every calculation engine must produce for the SAME returns matrix and weights, so the engine dropdown compares
// like with like. Rates/ratios only (double).
public record EngineResult(
    double[] AnnVol,                 // per asset, annualised
    double PortfolioAnnVol,
    double[] RiskContribution,       // fractions summing to 1, for the supplied weights
    double EffectiveBets,
    double Var, double Es,           // daily, positive loss fractions at alpha
    double[] ErcWeights);            // equal-risk-contribution weights for the same covariance

public interface IRiskEngine
{
    // "plain" | "mathnet" | "python"
    string Name { get; }
    // returns: T x N simple daily returns; weights: length N, sum 1. Throws EngineUnavailableException when the engine can't run.
    Task<EngineResult> Compute(double[,] returns, double[] weights, double alpha, CancellationToken ct);
}

public class EngineUnavailableException(string message, Exception? inner = null) : Exception(message, inner);
