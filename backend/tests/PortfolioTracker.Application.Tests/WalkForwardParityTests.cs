using System.Globalization;
using System.Text.Json;
using PortfolioTracker.Application.Common.Finance;
using Xunit;
using Xunit.Abstractions;

namespace PortfolioTracker.Application.Tests;

// Parity of the C# walk-forward engine and strategies with the Python reference (backend_py/quant_py).
// Golden fixtures: quant/golden/, exported by backend_py/scripts/export_golden.py from the TRAIN window only (the test window is
// never read), copied next to the test binaries by the csproj. They are engine fixtures, not research trials: several cases use
// deliberately extreme parameters (low kill drawdown / calendar-year cap, lag 0 and 2, live_from, a late-listed name) so every
// branch of the engine is compared, not just the main train run (where the kill rule never fires).
// Dates and numbers are parsed with the invariant culture (a th-TH culture would read years as Buddhist Era).
public class WalkForwardParityTests
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly string Dir = Path.Combine(AppContext.BaseDirectory, "golden");
    readonly ITestOutputHelper _out;
    public WalkForwardParityTests(ITestOutputHelper output) => _out = output;

    static DateOnly D(string s) => DateOnly.ParseExact(s, "yyyy-MM-dd", Inv);
    static double N(string s) => s.Length == 0 ? double.NaN : double.Parse(s, NumberStyles.Float, Inv);

    sealed record Fixtures(
        DateOnly[] Dates, string[] Header, double[][] Rows, JsonElement Engine, JsonElement Cases,
        Dictionary<string, List<string[]>> Nav, Dictionary<string, List<string[]>> Weights);

    static readonly Lazy<Fixtures> Loaded = new(() =>
    {
        var lines = File.ReadAllLines(Path.Combine(Dir, "prices_train.csv"));
        var header = lines[0].Split(',');
        var dates = new List<DateOnly>(); var rows = new List<double[]>();
        foreach (var line in lines.Skip(1))
        {
            var p = line.Split(',');
            dates.Add(D(p[0]));
            rows.Add(p.Skip(1).Select(N).ToArray());
        }
        var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(Dir, "cases.json"))).RootElement;
        static Dictionary<string, List<string[]>> Group(string path)
        {
            var d = new Dictionary<string, List<string[]>>();
            foreach (var line in File.ReadAllLines(path).Skip(1))
            {
                var p = line.Split(',');
                if (!d.TryGetValue(p[0], out var list)) d[p[0]] = list = new();
                list.Add(p);
            }
            return d;
        }
        return new Fixtures(dates.ToArray(), header.Skip(1).ToArray(), rows.ToArray(), json.GetProperty("engine"),
                            json.GetProperty("cases"), Group(Path.Combine(Dir, "nav.csv")), Group(Path.Combine(Dir, "weights.csv")));
    });

    static PriceTable Table(Fixtures f, IReadOnlyList<string> columns, bool addCash = false)
    {
        var idx = columns.Select(c => c == "CASH" ? -1 : Array.IndexOf(f.Header, c)).ToArray();
        for (var k = 0; k < idx.Length; k++) if (idx[k] == -1 && columns[k] != "CASH") throw new InvalidOperationException($"no column {columns[k]}");
        var cash = columns.Contains("CASH")
            ? WalkForward.CashSeries(f.Dates.Length, f.Engine.GetProperty("cash_annual").GetDouble(), f.Engine.GetProperty("annualization").GetInt32())
            : null;
        var px = new double[f.Dates.Length, columns.Count];
        for (var i = 0; i < f.Dates.Length; i++)
            for (var k = 0; k < columns.Count; k++) px[i, k] = idx[k] >= 0 ? f.Rows[i][idx[k]] : cash![i];
        return new PriceTable(f.Dates, columns.ToArray(), px);
    }

    static WalkForwardOptions Options(Fixtures f, JsonElement c)
    {
        var e = f.Engine;
        var sp = e.GetProperty("strategy_params").GetProperty(c.GetProperty("strategy").GetString()!);
        KillRule? kill = null;
        if (c.GetProperty("kill").ValueKind == JsonValueKind.Object)
        {
            var k = c.GetProperty("kill");
            double? Opt(string n) => k.GetProperty(n).ValueKind == JsonValueKind.Null ? null : k.GetProperty(n).GetDouble();
            kill = new KillRule(Opt("max_drawdown"), k.GetProperty("cooldown_days").GetInt32(), Opt("calendar_year_cap"));
        }
        var lf = c.GetProperty("live_from");
        return new WalkForwardOptions
        {
            Lookback = e.GetProperty("lookback").GetInt32(), MaxWeight = e.GetProperty("max_weight").GetDouble(),
            MinNames = e.GetProperty("min_names").GetInt32(), BpsPerSide = e.GetProperty("bps_per_side").GetDouble(),
            CashAnnual = e.GetProperty("cash_annual").GetDouble(), Annualization = e.GetProperty("annualization").GetInt32(),
            End = D(e.GetProperty("end").GetString()!), Lag = c.GetProperty("lag").GetInt32(), Kill = kill,
            LiveFrom = lf.ValueKind == JsonValueKind.String ? D(lf.GetString()!) : null,
            Params = new StrategyParams(
                sp.TryGetProperty("fista_iterations", out var fi) ? fi.GetInt32() : 5000,
                sp.TryGetProperty("skip_days", out var sd) ? sd.GetInt32() : 21,
                sp.TryGetProperty("tilt_strength", out var ts) ? ts.GetDouble() : 0.5),
        };
    }

    // Closed-form rules agree to rounding; the iterative ones (ERC Newton, min-variance FISTA) to the solver tolerance.
    static double Tol(string name) => name.StartsWith("erc") || name.StartsWith("min_variance") || name.StartsWith("momentum") ? 1e-5 : 1e-9;

    void Compare(string name, WalkForwardResult r, Fixtures f, JsonElement c, bool compareWeights)
    {
        var tol = Tol(name);
        var nav = f.Nav[name];
        Assert.Equal(c.GetProperty("n_days").GetInt32(), r.Dates.Length);
        Assert.Equal(nav.Count, r.Dates.Length);
        Assert.Equal(c.GetProperty("first").GetString(), r.Dates[0].ToString("yyyy-MM-dd"));
        Assert.Equal(c.GetProperty("last").GetString(), r.Dates[^1].ToString("yyyy-MM-dd"));
        Assert.Equal(c.GetProperty("events").EnumerateArray().Select(x => x.GetString()).ToArray(), r.Events.ToArray());

        double dNav = 0, dTurn = 0, dCost = 0;
        for (var i = 0; i < nav.Count; i++)
        {
            var row = nav[i];
            Assert.True(D(row[1]) == r.Dates[i], $"{name}: date {i} {row[1]} vs {r.Dates[i]:yyyy-MM-dd}");
            Assert.True((row[5] == "1") == r.InCash[i], $"{name}: in_cash differs on {row[1]}");
            dNav = Math.Max(dNav, Math.Abs(N(row[2]) - r.Nav[i]));
            dTurn = Math.Max(dTurn, Math.Abs(N(row[3]) - r.Turnover[i]));
            dCost = Math.Max(dCost, Math.Abs(N(row[4]) - r.Cost[i]));
        }
        double dW = 0;
        if (compareWeights)
        {
            var g = f.Weights[name];
            Assert.Equal(c.GetProperty("n_trades").GetInt32(), r.Weights.Count);
            Assert.Equal(r.Weights.Count * r.Symbols.Length, g.Count);
            var k = 0;
            foreach (var (date, w) in r.Weights)
                for (var j = 0; j < r.Symbols.Length; j++, k++)
                {
                    Assert.True(D(g[k][1]) == date && g[k][2] == r.Symbols[j], $"{name}: weight row {k} is {g[k][1]} {g[k][2]}, expected {date:yyyy-MM-dd} {r.Symbols[j]}");
                    dW = Math.Max(dW, Math.Abs(N(g[k][3]) - w[j]));
                }
        }
        _out.WriteLine($"{name,-28} days {r.Dates.Length,4} trades {r.Weights.Count,3} events {r.Events.Count} | max|diff| nav {dNav:E2} turnover {dTurn:E2} cost {dCost:E2} weights {dW:E2} (tol {tol:E0})");
        Assert.True(dNav <= tol, $"{name}: NAV differs by {dNav:E3}");
        Assert.True(dTurn <= tol, $"{name}: turnover differs by {dTurn:E3}");
        Assert.True(dCost <= tol, $"{name}: cost differs by {dCost:E3}");
        Assert.True(dW <= tol, $"{name}: weights differ by {dW:E3}");
    }

    public static IEnumerable<object[]> StrategyCases() =>
        new[] { "equal", "inverse_vol", "erc", "min_variance", "momentum_tilt", "equal_lag0", "equal_lag2", "equal_kill_dd",
                "equal_kill_cap", "inverse_vol_overlay_locked", "erc_live_from", "erc_scb_late" }.Select(n => new object[] { n });

    [Theory]
    [MemberData(nameof(StrategyCases))]
    public void Strategy_matches_python(string name)
    {
        var f = Loaded.Value;
        var c = f.Cases.GetProperty(name);
        var cols = c.GetProperty("columns").EnumerateArray().Select(x => x.GetString()!).ToArray();
        var r = WalkForward.Run(Table(f, cols), c.GetProperty("strategy").GetString()!, Options(f, c));
        Compare(name, r, f, c, compareWeights: true);
    }

    [Theory]
    [InlineData("tdex_gold_60_40")]
    [InlineData("tdex_cash_60_40")]
    [InlineData("tdex_hold")]
    public void Fixed_mix_baseline_matches_python(string name)
    {
        var f = Loaded.Value;
        var c = f.Cases.GetProperty(name);
        var mix = c.GetProperty("mix").EnumerateObject().ToArray();
        var cols = mix.Select(m => m.Name == "GOLD_TH" ? "GOLD_TH" : m.Name).ToArray();
        var target = mix.Select(m => m.Value.GetDouble()).ToArray();
        var r = WalkForward.RunFixedMix(Table(f, cols), target, D(c.GetProperty("start").GetString()!),
                                        c.GetProperty("bps_per_side").GetDouble(), end: D(f.Engine.GetProperty("end").GetString()!));
        Compare(name, r, f, c, compareWeights: false);
    }

    [Fact]
    public void Fixtures_cover_every_engine_branch_and_stop_at_train_end()
    {
        var f = Loaded.Value;
        Assert.True(f.Dates[^1] <= D(f.Engine.GetProperty("end").GetString()!), "golden prices must stop at train_end");
        Assert.Equal(new DateOnly(2024, 10, 31), f.Dates[^1]);
        string[] Ev(string n) => f.Cases.GetProperty(n).GetProperty("events").EnumerateArray().Select(x => x.GetString()!).ToArray();
        Assert.Contains(Ev("equal_kill_dd"), e => e.EndsWith("drawdown -> cash"));
        Assert.Contains(Ev("equal_kill_dd"), e => e.EndsWith("re-enter"));
        Assert.Contains(Ev("equal_kill_cap"), e => e.EndsWith("calendar-year cap -> cash"));
        Assert.Contains(Ev("equal_kill_cap"), e => e.EndsWith("re-enter"));
        // the late-listed name (SCB.BK) must really enter point-in-time: absent at the first trade, present later
        var w = f.Weights["erc_scb_late"].Where(x => x[2] == "SCB.BK").ToList();
        Assert.Equal(0.0, N(w[0][3]));
        Assert.Contains(w, x => N(x[3]) > 0);
    }

    [Fact]
    public void No_look_ahead_a_signal_is_never_traded_before_its_lag_has_elapsed()
    {
        var f = Loaded.Value;
        var cols = f.Cases.GetProperty("equal").GetProperty("columns").EnumerateArray().Select(x => x.GetString()!).ToArray();
        var o = Options(f, f.Cases.GetProperty("equal"));
        var tbl = Table(f, cols);
        var r1 = WalkForward.Run(tbl, "equal", o);
        var r2 = WalkForward.Run(tbl, "equal", o with { Lag = 2 });
        // the lag-2 book executes its first trade exactly one trading day after the lag-1 book
        var all = f.Dates;
        Assert.Equal(all[Array.IndexOf(all, r1.Dates[0]) + 1], r2.Dates[0]);
    }

    [Fact]
    public void Prices_past_the_locked_end_are_refused()
    {
        var f = Loaded.Value;
        var cols = f.Cases.GetProperty("equal").GetProperty("columns").EnumerateArray().Select(x => x.GetString()!).ToArray();
        var o = Options(f, f.Cases.GetProperty("equal")) with { End = new DateOnly(2024, 10, 30) };
        Assert.Throws<ArgumentException>(() => WalkForward.Run(Table(f, cols), "equal", o));
    }

    // ---- statistics parity (stats.json / held.csv, exported by export_golden.py) -------------------------------------------------

    static readonly Lazy<JsonElement> StatsJson = new(() => JsonDocument.Parse(File.ReadAllText(Path.Combine(Dir, "stats.json"))).RootElement);

    static (WalkForwardResult Res, PriceTable Table) RunCase(Fixtures f, string name)
    {
        var c = f.Cases.GetProperty(name);
        if (c.GetProperty("kind").GetString() == "fixed_mix")
        {
            var mix = c.GetProperty("mix").EnumerateObject().ToArray();
            var tbl = Table(f, mix.Select(m => m.Name).ToArray());
            return (WalkForward.RunFixedMix(tbl, mix.Select(m => m.Value.GetDouble()).ToArray(), D(c.GetProperty("start").GetString()!),
                                            c.GetProperty("bps_per_side").GetDouble()), tbl);
        }
        var t = Table(f, c.GetProperty("columns").EnumerateArray().Select(x => x.GetString()!).ToArray());
        return (WalkForward.Run(t, c.GetProperty("strategy").GetString()!, Options(f, c)), t);
    }

    public static IEnumerable<object[]> AllCases() =>
        StrategyCases().Concat(new[] { "tdex_gold_60_40", "tdex_cash_60_40", "tdex_hold" }.Select(n => new object[] { n }));

    [Theory]
    [MemberData(nameof(AllCases))]
    public void Summary_calendar_years_breaches_and_tracking_error_match_python(string name)
    {
        var f = Loaded.Value; var st = StatsJson.Value;
        var tol = Tol(name);
        var rf = st.GetProperty("rf_annual").GetDouble(); var alpha = st.GetProperty("alpha").GetDouble();
        var (res, _) = RunCase(f, name);
        var r = WalkForwardStats.DailyReturns(res.Nav);
        var s = WalkForwardStats.Summarize(res.Dates, r, res.Turnover, rf, alpha);
        var g = st.GetProperty("summary").GetProperty(name);
        double G(string k) => g.GetProperty(k).GetDouble();
        Assert.Equal((int)G("days"), s.Days);
        var diffs = new (string, double, double)[]
        {
            ("final_nav", G("final_nav"), s.FinalNav), ("cagr", G("cagr"), s.Cagr), ("ann_vol", G("ann_vol"), s.AnnVol),
            ("sharpe", G("sharpe"), s.Sharpe), ("max_drawdown", G("max_drawdown"), s.MaxDrawdown),
            ("var95_daily", G("var95_daily"), s.Var95Daily), ("es95_daily", G("es95_daily"), s.Es95Daily),
            ("worst_calendar_year", G("worst_calendar_year"), s.WorstCalendarYear), ("turnover_per_year", G("turnover_per_year"), s.TurnoverPerYear!.Value),
        };
        foreach (var (k, want, got) in diffs) Assert.True(Math.Abs(want - got) <= tol, $"{name}.{k}: python {want:R} vs C# {got:R}");

        var cal = WalkForwardStats.CalendarYearReturns(res.Dates, r);
        var wantCal = st.GetProperty("calendar").GetProperty(name).EnumerateArray().ToArray();
        Assert.Equal(wantCal.Length, cal.Count);
        for (var i = 0; i < cal.Count; i++)
        {
            Assert.Equal(wantCal[i].GetProperty("year").GetInt32(), cal[i].Year);
            Assert.Equal(wantCal[i].GetProperty("days").GetInt32(), cal[i].Days);
            Assert.True(Math.Abs(wantCal[i].GetProperty("return").GetDouble() - cal[i].Return) <= tol, $"{name}: calendar {cal[i].Year}");
        }
        var b = st.GetProperty("breach").GetProperty(name);
        var br = WalkForwardStats.CountCapBreaches(cal, st.GetProperty("loss_cap").GetDouble());
        Assert.Equal(b.GetProperty("breach_years").EnumerateArray().Select(x => x.GetInt32()).ToArray(), br.BreachYears.ToArray());
        Assert.Equal(b.GetProperty("n_breach").GetInt32(), br.NBreach);
        Assert.Equal(b.GetProperty("n_years").GetInt32(), br.NYears);
        Assert.Equal(b.GetProperty("partial_years").EnumerateArray().Select(x => x.GetInt32()).ToArray(), br.PartialYears.ToArray());

        var (best, _) = RunCase(f, st.GetProperty("best_baseline").GetString()!);
        var te = WalkForwardStats.TrackingError(res.Dates, r, best.Dates, WalkForwardStats.DailyReturns(best.Nav));
        Assert.True(Math.Abs(st.GetProperty("tracking_error").GetProperty(name).GetDouble() - te) <= tol, $"{name}: tracking error");
        _out.WriteLine($"{name,-28} stats ok (sharpe {s.Sharpe:F4}, mdd {s.MaxDrawdown:F4}, tracking error {te:F4})");
    }

    [Theory]
    [InlineData("erc")]
    [InlineData("equal_kill_dd")]
    [InlineData("erc_scb_late")]
    public void Risk_contribution_at_start_and_deepest_drawdown_matches_python(string name)
    {
        var f = Loaded.Value; var st = StatsJson.Value;
        var (res, tbl) = RunCase(f, name);
        var rows = st.GetProperty("risk_contribution").GetProperty(name).EnumerateArray().ToArray();
        var at = new Dictionary<string, int> { ["start"] = 0, ["deepest_drawdown"] = WalkForwardStats.DeepestDrawdownIndex(res.Nav) };
        double worst = 0;
        foreach (var when in at.Keys)
        {
            var mine = WalkForwardStats.RiskContributionAt(tbl, res, at[when]);
            var py = rows.Where(x => x.GetProperty("when").GetString() == when).ToArray();
            Assert.Equal(py.Length, mine.Count);
            Assert.Equal(py[0].GetProperty("date").GetString(), res.Dates[at[when]].ToString("yyyy-MM-dd"));
            for (var j = 0; j < mine.Count; j++)
            {
                Assert.Equal(py[j].GetProperty("symbol").GetString(), mine[j].Symbol);
                worst = Math.Max(worst, Math.Abs(py[j].GetProperty("weight").GetDouble() - mine[j].Weight));
                worst = Math.Max(worst, Math.Abs(py[j].GetProperty("risk_contribution").GetDouble() - mine[j].RiskContribution));
            }
        }
        _out.WriteLine($"{name}: risk contribution max|diff| {worst:E2} (start day 0, deepest drawdown day {at["deepest_drawdown"]})");
        Assert.True(worst <= 1e-8, $"{name}: risk contribution differs by {worst:E3}");
    }

    [Theory]
    [InlineData("equal_kill_dd")]
    [InlineData("erc_scb_late")]
    public void Held_weights_match_python(string name)
    {
        var f = Loaded.Value;
        var (res, _) = RunCase(f, name);
        var rows = File.ReadAllLines(Path.Combine(Dir, "held.csv")).Skip(1).Select(l => l.Split(',')).Where(p => p[0] == name).ToArray();
        Assert.Equal(res.Dates.Length * res.Symbols.Length, rows.Length);
        double worst = 0; var k = 0;
        for (var i = 0; i < res.Dates.Length; i++)
            for (var j = 0; j < res.Symbols.Length; j++, k++)
            {
                Assert.True(D(rows[k][1]) == res.Dates[i] && rows[k][2] == res.Symbols[j], $"{name}: held row {k}");
                worst = Math.Max(worst, Math.Abs(N(rows[k][3]) - res.Held[i][j]));
            }
        _out.WriteLine($"{name}: held weights max|diff| {worst:E2}");
        Assert.True(worst <= Tol(name), $"{name}: held weights differ by {worst:E3}");
    }
}
