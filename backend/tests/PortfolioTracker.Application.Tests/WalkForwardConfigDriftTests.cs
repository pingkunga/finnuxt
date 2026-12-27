using System.Text.Json;
using PortfolioTracker.Application.Features.Research;
using Xunit;

namespace PortfolioTracker.Application.Tests;

// ResearchOptions is the app's single copy of the locked research parameters. If quant/config/research.json or quant/locks/limits.json
// changes (or this class does) without the other, the app would silently run a different study than the report describes: fail here.
public class WalkForwardConfigDriftTests
{
    static string RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "quant", "config", "research.json"))) return d.FullName;
        throw new InvalidOperationException("quant/config/research.json not found above the test binaries");
    }

    static JsonElement Read(string rel) => JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot(), rel))).RootElement;

    [Fact]
    public void ResearchOptions_match_research_json_and_limits_json()
    {
        var cfg = Read("quant/config/research.json");
        var lim = Read("quant/locks/limits.json");
        var o = new ResearchOptions();
        var wf = cfg.GetProperty("walkforward"); var uni = cfg.GetProperty("universe");
        Assert.Equal(wf.GetProperty("lookback_days").GetInt32(), o.Lookback);
        Assert.Equal(wf.GetProperty("execution_lag_days").GetInt32(), o.LagDays);
        Assert.Equal("month_end", wf.GetProperty("rebalance").GetString());           // the engine's only scheduled rebalance
        Assert.Equal(uni.GetProperty("max_weight").GetDouble(), o.MaxWeight);
        Assert.Equal(uni.GetProperty("min_names").GetInt32(), o.MinNames);
        Assert.Equal(cfg.GetProperty("costs").GetProperty("bps_per_side").GetDouble(), o.BpsPerSide);
        Assert.Equal(cfg.GetProperty("risk_free_annual").GetDouble(), o.RiskFreeAnnual);
        Assert.Equal(cfg.GetProperty("baselines").GetProperty("cash_annual").GetDouble(), o.CashAnnual);
        Assert.Equal(cfg.GetProperty("annualization_days").GetInt32(), o.Annualization);
        Assert.Equal(cfg.GetProperty("primary_config").GetString(), o.PrimaryStrategy);
        var strat = cfg.GetProperty("strategies");
        Assert.Equal(strat.GetProperty("min_variance").GetProperty("fista_iterations").GetInt32(), o.FistaIterations);
        Assert.Equal(strat.GetProperty("momentum_tilt").GetProperty("skip_days").GetInt32(), o.SkipDays);
        Assert.Equal(strat.GetProperty("momentum_tilt").GetProperty("tilt_strength").GetDouble(), o.TiltStrength);
        Assert.Equal(new[] { "equal", "erc", "inverse_vol", "min_variance", "momentum_tilt" },
                     strat.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal));
        var rl = cfg.GetProperty("risk_limits");
        Assert.Equal(rl.GetProperty("var_es_alpha").GetDouble(), o.VarEsAlpha);
        Assert.Equal(rl.GetProperty("calendar_year_loss_cap").GetDouble(), o.CalendarYearLossCap);
        Assert.Equal(rl.GetProperty("kill_rule").GetProperty("cooldown_trading_days").GetInt32(), o.CooldownDays);

        // derived limits (TRAIN only) and the locked universe
        Assert.Equal(lim.GetProperty("kill_drawdown").GetDouble(), o.KillDrawdown);
        Assert.Equal(lim.GetProperty("mdd_limit").GetDouble(), o.KillDrawdown);
        Assert.Equal(lim.GetProperty("var95_daily_limit").GetDouble(), o.Var95DailyLimit);
        Assert.Equal(lim.GetProperty("es95_daily_limit").GetDouble(), o.Es95DailyLimit);
        Assert.Equal(lim.GetProperty("calendar_year_loss_cap").GetDouble(), o.CalendarYearLossCap);
        Assert.Equal(lim.GetProperty("best_baseline").GetString(), o.BestBaseline);
        Assert.Equal(lim.GetProperty("universe").EnumerateArray().Select(x => x.GetString()!).OrderBy(x => x, StringComparer.Ordinal),
                     o.LockedUniverse.OrderBy(x => x, StringComparer.Ordinal));

        // symbols and baseline mixes: the research config's "GOLD_TH" is "GOLD_TH_BAR" in price_history
        Assert.Equal(cfg.GetProperty("benchmark").GetProperty("symbol").GetString(), o.BenchmarkSymbol);
        string Db(string k) => k == "GOLD_TH" ? o.GoldSymbol : k;
        var list = cfg.GetProperty("baselines").GetProperty("list");
        foreach (var name in new[] { "tdex_gold_60_40", "tdex_cash_60_40", "tdex_hold" })
        {
            var want = list.GetProperty(name).EnumerateObject().ToDictionary(p => Db(p.Name), p => p.Value.GetDouble());
            Assert.Equal(want.OrderBy(k => k.Key, StringComparer.Ordinal), o.Baselines[name].OrderBy(k => k.Key, StringComparer.Ordinal));
        }
        Assert.Equal(3, o.Baselines.Count);
    }
}
