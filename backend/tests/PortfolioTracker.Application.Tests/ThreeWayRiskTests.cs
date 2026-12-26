using PortfolioTracker.Application.Common.Finance;
using PortfolioTracker.QuantRef;
using Xunit;

namespace PortfolioTracker.Application.Tests;

// Hand-written C# (RiskMath) vs C# + MathNet (MathNetRisk). Python/numpy/scipy golden values are checked in RiskMathTests.
public class ThreeWayRiskTests
{
    [Theory]
    [InlineData(60)] [InlineData(99)] [InlineData(100)] [InlineData(101)] [InlineData(725)]
    public void VarEs_plain_equals_mathnet(int n)
    {
        var rnd = new Random(n);
        var r = Enumerable.Range(0, n).Select(_ => (rnd.NextDouble() - 0.5) * 0.05).ToArray();
        var a = RiskMath.HistoricalVarEs(r, 0.95);
        var b = MathNetRisk.HistoricalVarEs(r, 0.95);
        Assert.Equal(a.Var, b.Var, 12);
        Assert.Equal(a.Es, b.Es, 12);
    }

    [Fact]
    public void Erc_plain_equals_mathnet_on_random_spd()
    {
        var rnd = new Random(4);
        const int n = 8;
        var a = new double[n, n];
        for (var i = 0; i < n; i++) for (var j = 0; j < n; j++) a[i, j] = rnd.NextDouble() * 2 - 1;
        var cov = new double[n, n];
        for (var i = 0; i < n; i++)
            for (var j = 0; j < n; j++)
            {
                double s = 0; for (var k = 0; k < n; k++) s += a[i, k] * a[j, k];
                cov[i, j] = (s + (i == j ? 2.0 : 0.0)) / 8000.0;
            }
        var plain = RiskMath.ErcWeights(cov);
        var lib = MathNetRisk.ErcWeights(cov);
        for (var i = 0; i < n; i++) Assert.Equal(plain[i], lib[i], 6);
    }
}
