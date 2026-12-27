using System.Globalization;
using System.Text.Json;
using PortfolioTracker.Application.Common.Exceptions;
using PortfolioTracker.Application.Features.Research;
using PortfolioTracker.Application.Features.Risk;
using PortfolioTracker.Domain.Entities;
using Xunit;

namespace PortfolioTracker.Application.Tests;

// The endpoint's handler on the TRAIN golden prices (quant/golden/prices_train.csv, copied next to the binaries): it must reproduce the
// Python numbers in stats.json, apply the same data preparation as Python (filled-holiday rule, coverage rule, carry-forward), and
// report problems per strategy/baseline instead of failing. Nothing here reads the test window.
public class WalkForwardHandlerTests
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly string Dir = Path.Combine(AppContext.BaseDirectory, "golden");
    static readonly Guid UserId = Guid.NewGuid();
    static readonly string[] Equities = ["AIMCG.BK", "BEM.BK", "CKP.BK", "CPNREIT.BK", "EGCO.BK", "EPG.BK", "LPN.BK", "MAJOR.BK", "OR.BK",
        "PROSPECT.BK", "PTTGC.BK", "ROJNA.BK", "SCB.BK", "SPRIME.BK", "TFM.BK", "TTB.BK"];

    static DateOnly D(string s) => DateOnly.ParseExact(s, "yyyy-MM-dd", Inv);

    sealed record Golden(string[] Header, List<(DateOnly Date, double[] Values)> Rows);

    static readonly Lazy<Golden> Prices = new(() =>
    {
        var lines = File.ReadAllLines(Path.Combine(Dir, "prices_train.csv"));
        var header = lines[0].Split(',').Skip(1).ToArray();
        var rows = lines.Skip(1).Select(l => l.Split(',')).Select(p => (D(p[0]), p.Skip(1).Select(x => x.Length == 0 ? double.NaN : double.Parse(x, NumberStyles.Float, Inv)).ToArray())).ToList();
        return new Golden(header, rows);
    });

    static readonly Lazy<JsonElement> Stats = new(() => JsonDocument.Parse(File.ReadAllText(Path.Combine(Dir, "stats.json"))).RootElement);

    static GetWalkForwardHandler Handler(TestDb db, string? limit = null, ResearchOptions? o = null) =>
        new(db, o ?? new ResearchOptions(), new RiskOptions { MaxPriceDate = limit });

    // Holdings = the 16 equities (or `held`), prices from the golden train file. Gold/TDEX rows are public series with no owner.
    static TestDb Seed(string[]? held = null, DateOnly? goldUntil = null, bool withTdex = true, bool withGold = true,
                       IEnumerable<(DateOnly Date, double Flat)>? extraFlatDays = null)
    {
        var g = Prices.Value;
        var db = TestDb.Create();
        var pf = new Portfolio { Id = Guid.NewGuid(), UserId = UserId, Name = "P", Type = PortfolioType.Broker };
        db.Portfolios.Add(pf);
        var asOf = g.Rows[^1].Date;
        foreach (var t in held ?? Equities)
        {
            var asset = new Asset { Id = Guid.NewGuid(), PortfolioId = pf.Id, UserId = UserId, Name = t, Ticker = t, Category = AssetCategory.StockPort, Unit = AssetUnit.Share };
            db.Assets.Add(asset);
            db.Positions.Add(new Position { Id = Guid.NewGuid(), AssetId = asset.Id, UserId = UserId, AsOfDate = asOf, Quantity = 1, Price = 100m, MarketValue = 100m });
        }
        void Add(string symbol, DateOnly d, double v) =>
            db.PriceHistory.Add(new PriceHistory { Symbol = symbol, PriceDate = d, Close = (decimal)v, AdjClose = (decimal)v, Currency = "THB" });
        foreach (var (date, values) in g.Rows)
        {
            for (var j = 0; j < g.Header.Length; j++)
            {
                var sym = g.Header[j];
                if (double.IsNaN(values[j])) continue;
                if (sym == "TDEX.BK") { if (withTdex) Add(sym, date, values[j]); }
                else if (sym == "GOLD_TH") { if (withGold && (goldUntil is null || date <= goldUntil)) Add("GOLD_TH_BAR", date, values[j]); }
                else Add(sym, date, values[j]);
            }
        }
        if (extraFlatDays is not null)   // a non-trading day filled with the previous close for every equity
            foreach (var (date, _) in extraFlatDays)
            {
                var prev = g.Rows.Last(r => r.Date < date);
                for (var j = 0; j < g.Header.Length; j++)
                    if (Equities.Contains(g.Header[j]) && !double.IsNaN(prev.Values[j])) Add(g.Header[j], date, prev.Values[j]);
            }
        db.SaveChanges();
        return db;
    }

    static readonly DateOnly TrainEnd = new(2024, 10, 31);

    static void Near(double pythonFraction, double pct, string what, double scale = 100.0) =>
        Assert.True(Math.Abs(pythonFraction * scale - pct) <= 6e-5, $"{what}: python {pythonFraction * scale:R} vs api {pct:R}");

    [Fact]
    public async Task Reproduces_the_python_train_numbers_for_every_strategy_and_baseline()
    {
        using var db = Seed();
        var r = await Handler(db).Handle(new WalkForwardQuery(null, TrainEnd, null), default);
        Assert.Equal("ok", r.Status);
        Assert.Equal(15, r.Universe.Count);
        Assert.DoesNotContain("SCB.BK", r.Universe);
        Assert.Contains(r.Excluded, e => e.Ticker == "SCB.BK" && e.Reason.Contains("starts 2022-04-20"));
        Assert.True(r.Limits.MatchesLockedUniverse);
        Assert.Equal(TrainEnd, r.To);
        var st = Stats.Value;
        foreach (var run in r.Strategies.Concat(r.Baselines))
        {
            Assert.True(run.Available, $"{run.Name}: {run.Message}");
            var g = st.GetProperty("summary").GetProperty(run.Name);
            double G(string k) => g.GetProperty(k).GetDouble();
            Assert.Equal((int)G("days"), run.Summary!.Days);
            Near(G("cagr"), run.Summary.CagrPct, run.Name + " cagr");
            Near(G("ann_vol"), run.Summary.AnnVolPct, run.Name + " vol");
            Near(G("sharpe"), run.Summary.Sharpe, run.Name + " sharpe", 1.0);
            Near(G("max_drawdown"), run.Summary.MaxDrawdownPct, run.Name + " mdd");
            Near(G("var95_daily"), run.Summary.Var95DailyPct, run.Name + " var");
            Near(G("es95_daily"), run.Summary.Es95DailyPct, run.Name + " es");
            Near(G("turnover_per_year"), run.Summary.TurnoverPerYear, run.Name + " turnover", 1.0);
            Near(g.GetProperty("worst_calendar_year").GetDouble(), run.Summary.WorstCalendarYearPct, run.Name + " worst year");
            Near(st.GetProperty("tracking_error").GetProperty(run.Name).GetDouble(), run.TrackingErrorPct!.Value, run.Name + " tracking error");
            var years = st.GetProperty("calendar").GetProperty(run.Name).EnumerateArray().ToArray();
            Assert.Equal(years.Select(y => y.GetProperty("year").GetInt32()), run.Years.Select(y => y.Year));
            Assert.Equal(years.Select(y => y.GetProperty("days").GetInt32()), run.Years.Select(y => y.Days));
            Assert.Equal(st.GetProperty("breach").GetProperty(run.Name).GetProperty("breach_years").EnumerateArray().Select(x => x.GetInt32()), run.CapBreachYears);
            Assert.Equal(st.GetProperty("breach").GetProperty(run.Name).GetProperty("partial_years").EnumerateArray().Select(x => x.GetInt32()), run.PartialYears);
        }
        // risk contribution of the primary strategy (erc): start and deepest drawdown, weights and contributions in percent
        foreach (var when in new[] { "start", "deepest_drawdown" })
        {
            var mine = r.RiskContribution.Single(x => x.When == when);
            var py = st.GetProperty("risk_contribution").GetProperty("erc").EnumerateArray().Where(x => x.GetProperty("when").GetString() == when).ToArray();
            Assert.Equal(py[0].GetProperty("date").GetString(), mine.Date.ToString("yyyy-MM-dd"));
            foreach (var row in mine.Rows)
            {
                var p = py.Single(x => x.GetProperty("symbol").GetString() == row.Ticker);
                Near(p.GetProperty("weight").GetDouble(), row.WeightPct, $"{when} {row.Ticker} weight");
                Near(p.GetProperty("risk_contribution").GetDouble(), row.RiskContributionPct, $"{when} {row.Ticker} rc");
            }
        }
    }

    [Fact]
    public async Task A_filled_non_trading_day_is_dropped_before_the_coverage_rule_and_changes_nothing()
    {
        var clean = await Handler(Seed()).Handle(new WalkForwardQuery(null, TrainEnd, null), default);
        var sunday = new DateOnly(2023, 6, 4);
        using var db = Seed(extraFlatDays: [(sunday, 0)]);
        var r = await Handler(db).Handle(new WalkForwardQuery(null, TrainEnd, null), default);
        Assert.Contains(sunday, r.DroppedFilledDays);
        Assert.Equal(clean.Strategies.Select(s => s.Summary!.Sharpe), r.Strategies.Select(s => s.Summary!.Sharpe));
        Assert.Equal(clean.Strategies.Select(s => s.Summary!.Days), r.Strategies.Select(s => s.Summary!.Days));
    }

    [Fact]
    public async Task The_data_cutoff_caps_the_window_and_nothing_later_is_read()
    {
        using var db = Seed();
        var cut = new DateOnly(2024, 3, 29);
        var r = await Handler(db).Handle(new WalkForwardQuery(null, TrainEnd, cut), default);          // caller's cut-off wins over `to`
        Assert.Equal(cut, r.DataLimit);
        Assert.True(r.To <= cut);
        Assert.All(r.Strategies.Where(s => s.Available).SelectMany(s => s.Nav), p => Assert.True(p.Date <= cut));
        var server = await Handler(db, limit: "2024-03-29").Handle(new WalkForwardQuery(null, null, null), default);   // server default applies without a caller value
        Assert.True(server.To <= cut);
        await Assert.ThrowsAsync<ValidationException>(() => Handler(db).Handle(new WalkForwardQuery(new DateOnly(2024, 5, 1), new DateOnly(2024, 4, 1), null), default));
    }

    [Fact]
    public async Task A_stale_gold_series_makes_only_the_gold_baseline_unavailable()
    {
        using var db = Seed(goldUntil: new DateOnly(2024, 8, 30));
        var r = await Handler(db).Handle(new WalkForwardQuery(null, TrainEnd, null), default);
        var gold = r.Baselines.Single(b => b.Name == "tdex_gold_60_40");
        Assert.False(gold.Available);
        Assert.Contains("GOLD_TH_BAR price is 2024-08-30", gold.Message);
        Assert.True(r.Baselines.Single(b => b.Name == "tdex_hold").Available);
        Assert.True(r.Baselines.Single(b => b.Name == "tdex_cash_60_40").Available);
        Assert.All(r.Strategies, s => Assert.True(s.Available));
        Assert.All(r.Strategies, s => Assert.Null(s.TrackingErrorPct));      // the best baseline is not available
    }

    [Fact]
    public async Task Missing_baseline_prices_are_reported_and_the_strategies_still_run()
    {
        using var db = Seed(withTdex: false, withGold: false);
        var r = await Handler(db).Handle(new WalkForwardQuery(null, TrainEnd, null), default);
        Assert.Equal("ok", r.Status);
        Assert.All(r.Baselines, b => Assert.False(b.Available));
        Assert.All(r.Strategies, s => Assert.True(s.Available));
    }

    [Fact]
    public async Task Only_the_callers_held_tickers_are_used_and_too_few_holdings_give_an_empty_result_with_a_reason()
    {
        using var db = Seed(held: ["AIMCG.BK", "BEM.BK", "CKP.BK", "OR.BK"]);
        var r = await Handler(db).Handle(new WalkForwardQuery(null, TrainEnd, null), default);
        Assert.Equal("insufficient_holdings", r.Status);
        Assert.Empty(r.Strategies);
        Assert.Contains("at least 5", r.Message);

        using var db2 = Seed(held: ["AIMCG.BK", "BEM.BK", "CKP.BK", "OR.BK", "TTB.BK"]);
        var r2 = await Handler(db2).Handle(new WalkForwardQuery(null, TrainEnd, null), default);
        Assert.Equal(["AIMCG.BK", "BEM.BK", "CKP.BK", "OR.BK", "TTB.BK"], r2.Universe);   // the other 11 stocks in price_history are ignored
        Assert.False(r2.Limits.MatchesLockedUniverse);
    }

    [Fact]
    public async Task The_response_carries_percentages_and_a_unitless_index_but_no_money()
    {
        using var db = Seed();
        var r = await Handler(db).Handle(new WalkForwardQuery(null, TrainEnd, null), default);
        var json = JsonSerializer.Serialize(r);
        foreach (var banned in new[] { "marketvalue", "amount", "quantity", "cost\"", "balance", "networth" })
            Assert.DoesNotContain(banned, json, StringComparison.OrdinalIgnoreCase);
        Assert.False(typeof(WalkForwardResponse).Assembly.GetTypes().Where(t => t.Namespace == typeof(GetWalkForwardHandler).Namespace && t.Name.StartsWith("Wf"))
            .SelectMany(t => t.GetProperties()).Any(p => p.PropertyType == typeof(decimal) || p.PropertyType == typeof(decimal?)), "no decimal (money) property in the research response");
        Assert.All(r.Strategies.Single(s => s.Name == "erc").Nav, p => Assert.InRange(p.Nav, 0.2, 5.0));   // an index near 1.0, not a THB amount
    }

    [Fact]
    public async Task The_overlay_flag_runs_the_locked_kill_rule_and_the_response_says_so()
    {
        using var db = Seed();
        var r = await Handler(db, o: new ResearchOptions { KillDrawdown = 0.12 }).Handle(new WalkForwardQuery(null, TrainEnd, null, Overlay: true), default);
        Assert.True(r.Overlay);
        Assert.Contains(r.Strategies.Where(s => s.Available), s => s.Events.Any(e => e.EndsWith("drawdown -> cash")));
    }
}
