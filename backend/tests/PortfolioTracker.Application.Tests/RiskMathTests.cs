using PortfolioTracker.Application.Common.Finance;
using Xunit;

namespace PortfolioTracker.Application.Tests;

// Same known answers and golden values as backend_py/tests (Python/numpy is the cross-language reference).
public class RiskMathTests
{
    static readonly double[,] Cov4 =
    {
        { 0.0400, 0.0060, 0.0020, 0.0010 },
        { 0.0060, 0.0900, 0.0150, 0.0030 },
        { 0.0020, 0.0150, 0.0225, 0.0040 },
        { 0.0010, 0.0030, 0.0040, 0.0100 },
    };

    [Fact]
    public void VarEs_known_answer_n100()
    {
        var r = Enumerable.Range(1, 100).Select(i => -i / 100.0).ToArray();   // k = 5
        var (var, es) = RiskMath.HistoricalVarEs(r, 0.95);
        Assert.Equal(0.96, var, 12);
        Assert.Equal(0.98, es, 12);
    }

    [Fact]
    public void VarEs_k_is_one_for_n20()
    {
        var r = Enumerable.Range(1, 20).Select(i => -i / 100.0).ToArray();
        var (var, es) = RiskMath.HistoricalVarEs(r, 0.95);
        Assert.Equal(0.20, var, 12);
        Assert.Equal(0.20, es, 12);
    }

    [Fact]
    public void VarEs_matches_python_golden_values()
    {
        var r = Enumerable.Range(1, 200).Select(i => (((i * 37) % 101) - 50) / 1000.0).ToArray();
        var a = RiskMath.HistoricalVarEs(r, 0.95);
        var b = RiskMath.HistoricalVarEs(r, 0.99);
        Assert.Equal(0.045, a.Var, 12); Assert.Equal(0.0475, a.Es, 12);
        Assert.Equal(0.049, b.Var, 12); Assert.Equal(0.0495, b.Es, 12);
    }

    [Fact]
    public void VarEs_is_order_independent_and_es_ge_var()
    {
        var rnd = new Random(1);
        var r = Enumerable.Range(0, 500).Select(_ => rnd.NextDouble() * 0.04 - 0.02).ToArray();
        var shuffled = r.OrderBy(_ => rnd.Next()).ToArray();
        var a = RiskMath.HistoricalVarEs(r); var b = RiskMath.HistoricalVarEs(shuffled);
        Assert.Equal(a, b);
        Assert.True(a.Es >= a.Var);
    }

    [Fact]
    public void VarEs_rejects_bad_input()
    {
        Assert.Throws<ArgumentException>(() => RiskMath.HistoricalVarEs(Array.Empty<double>()));
        Assert.Throws<ArgumentException>(() => RiskMath.HistoricalVarEs(new[] { 0.1, double.NaN }));
        Assert.Throws<ArgumentOutOfRangeException>(() => RiskMath.HistoricalVarEs(new[] { 0.1, 0.2 }, 1.0));
    }

    [Fact]
    public void Erc_diagonal_cov_is_inverse_vol()
    {
        var w = RiskMath.ErcWeights(new[,] { { 0.01, 0.0 }, { 0.0, 0.04 } });
        Assert.Equal(2.0 / 3.0, w[0], 7);
        Assert.Equal(1.0 / 3.0, w[1], 7);
    }

    [Fact]
    public void Erc_matches_python_golden_weights_and_has_equal_risk_contributions()
    {
        var w = RiskMath.ErcWeights(Cov4);
        double[] golden = { 0.220074582884, 0.129290572037, 0.243120438631, 0.407514406448 };
        for (var i = 0; i < 4; i++) Assert.Equal(golden[i], w[i], 9);
        Assert.Equal(1.0, w.Sum(), 9);

        var rc = new double[4];
        for (var i = 0; i < 4; i++) { double s = 0; for (var j = 0; j < 4; j++) s += Cov4[i, j] * w[j]; rc[i] = w[i] * s; }
        var total = rc.Sum();
        foreach (var c in rc) Assert.Equal(0.25, c / total, 6);
    }

    [Fact]
    public void Erc_rejects_non_square_and_not_positive_definite()
    {
        Assert.Throws<ArgumentException>(() => RiskMath.ErcWeights(new double[2, 3]));
        Assert.Throws<ArgumentException>(() => RiskMath.ErcWeights(new[,] { { 1.0, 2.0 }, { 2.0, 1.0 } }));
    }
}
