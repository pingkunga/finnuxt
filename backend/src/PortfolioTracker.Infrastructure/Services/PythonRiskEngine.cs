using System.Net.Http.Json;
using System.Text.Json;
using PortfolioTracker.Application.Features.Risk;

namespace PortfolioTracker.Infrastructure.Services;

// "Python" engine: sends the SAME returns matrix and weights to the numpy/scipy sidecar (backend_py/service) on the
// internal network. Only numbers cross the wire (no tickers, user ids or amounts). Any failure -> "unavailable" for this
// engine only; the page keeps working with the other engines.
public class PythonRiskEngine(HttpClient http) : IRiskEngine
{
    record Payload(double[][] Returns, double[] Weights, double Alpha);
    record Reply(double[] AnnVol, double PortfolioAnnVol, double[] RiskContribution, double EffectiveBets, double Var, double Es, double[] ErcWeights);

    public string Name => "python";

    public async Task<EngineResult> Compute(double[,] returns, double[] weights, double alpha, CancellationToken ct)
    {
        if (http.BaseAddress is null) throw new EngineUnavailableException("Python sidecar is not configured.");
        var rows = new double[returns.GetLength(0)][];
        for (var i = 0; i < rows.Length; i++)
        {
            rows[i] = new double[returns.GetLength(1)];
            for (var j = 0; j < rows[i].Length; j++) rows[i][j] = returns[i, j];
        }
        try
        {
            // Serialise first so the request carries a Content-Length (the sidecar rejects chunked bodies).
            var json = JsonSerializer.Serialize(new Payload(rows, weights, alpha), new JsonSerializerOptions(JsonSerializerDefaults.Web));
            using var res = await http.PostAsync("compute", new StringContent(json, System.Text.Encoding.UTF8, "application/json"), ct);
            res.EnsureSuccessStatusCode();
            var r = await res.Content.ReadFromJsonAsync<Reply>(new JsonSerializerOptions(JsonSerializerDefaults.Web), ct)
                    ?? throw new EngineUnavailableException("Python sidecar returned an empty reply.");
            return new EngineResult(r.AnnVol, r.PortfolioAnnVol, r.RiskContribution, r.EffectiveBets, r.Var, r.Es, r.ErcWeights);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or NotSupportedException)
        {
            if (ct.IsCancellationRequested) throw;
            throw new EngineUnavailableException("Python sidecar is not reachable.", e);
        }
    }
}
