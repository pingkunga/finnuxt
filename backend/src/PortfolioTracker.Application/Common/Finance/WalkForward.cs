namespace PortfolioTracker.Application.Common.Finance;

// Walk-forward simulation with no look-ahead. Literal port of backend_py/quant_py/walkforward.py and baselines.py (parity-tested
// against golden fixtures exported from Python, TRAIN window only). Timeline convention (pinned in quant/config/research.json):
//  - At the close of day t the strategy sees returns up to and including t and picks target weights. With Lag = L the trade is
//    executed at the close of t+L (main spec L = 1); the new weights earn returns from t+L+1. Cost = bps * traded value, charged at
//    the execution close. The first entry and the kill-rule exit are lagged the same way as every other trade.
//  - Between rebalances weights drift with prices. Turnover = sum |target - drifted|.
//  - A name is eligible only if it has `Lookback` consecutive finite returns ending at t (point-in-time, nothing is back-filled).
//  - Optional kill rule (drawdown from the live peak) and calendar-year loss cap, evaluated at the close of t on the executed NAV;
//    the exit to cash is queued like any decision and clears any queued rebalance.
//  - Cash earns CashAnnual. LiveFrom forces a first decision on the last trading day <= LiveFrom and nothing earlier.
// NAV, weights, turnover and cost are ratios of a unitless index that starts at 1.0 (no currency amount appears here), so double is
// the right type, like PortfolioRiskMath. THB amounts stay decimal elsewhere in the app.

public sealed record KillRule(double? MaxDrawdown, int CooldownDays = 21, double? CalendarYearCap = 0.25);

public sealed record WalkForwardOptions
{
    public int Lookback { get; init; } = 252;
    public double MaxWeight { get; init; } = 0.20;
    public int MinNames { get; init; } = 5;
    public double BpsPerSide { get; init; } = 20.0;
    public int Lag { get; init; }
    public double CashAnnual { get; init; }
    public int Annualization { get; init; } = 252;
    public KillRule? Kill { get; init; }
    public DateOnly? LiveFrom { get; init; }
    public DateOnly? End { get; init; }            // refuse prices after this date (the locked window end)
    public bool DailyRebalance { get; init; }      // month-end by default; daily is only for the reduction test
    public StrategyParams Params { get; init; } = new();
}

// Wide close table: Px[row, col] with NaN where a symbol has no price. Dates strictly ascending.
public sealed record PriceTable(DateOnly[] Dates, string[] Symbols, double[,] Px);

public sealed class WalkForwardResult
{
    public required DateOnly[] Dates { get; init; }         // live days (from the first execution)
    public required double[] Nav { get; init; }
    public required double[] Turnover { get; init; }        // traded value / NAV at each trade date (0 otherwise)
    public required double[] Cost { get; init; }            // fraction of NAV paid in cost
    public required bool[] InCash { get; init; }
    public required List<(DateOnly Date, double[] Weights)> Weights { get; init; }   // target weights at each execution date
    public required List<string> Events { get; init; }
    public required double[][] Held { get; init; }          // drifted weights at each live close, after any trade (as fractions of NAV)
    public required string[] Symbols { get; init; }
}

public static class WalkForward
{
    // p_t / p_{t-1} - 1, NaN when either price is missing; row i of the result belongs to prices.Dates[i + 1].
    public static double[,] SimpleReturns(double[,] px)
    {
        int t = px.GetLength(0), n = px.GetLength(1);
        var r = new double[Math.Max(t - 1, 0), n];
        for (var i = 1; i < t; i++)
            for (var j = 0; j < n; j++)
                r[i - 1, j] = px[i, j] / px[i - 1, j] - 1.0;     // NaN propagates
        return r;
    }

    // Last trading date of each (year, month) among `dates`.
    public static HashSet<DateOnly> MonthEnds(IReadOnlyList<DateOnly> dates)
    {
        var set = new HashSet<DateOnly>();
        for (var i = 0; i < dates.Count; i++)
            if (i == dates.Count - 1 || dates[i + 1].Year != dates[i].Year || dates[i + 1].Month != dates[i].Month) set.Add(dates[i]);
        return set;
    }

    public static WalkForwardResult Run(PriceTable prices, string strategy, WalkForwardOptions o)
    {
        if (o.End is { } end && prices.Dates[^1] > end)
            throw new ArgumentException($"prices extend past the allowed end {end:yyyy-MM-dd}: truncate before calling");
        if (!Strategies.Names.Contains(strategy)) throw new ArgumentException($"unknown strategy '{strategy}'", nameof(strategy));

        var R = SimpleReturns(prices.Px);
        var dates = prices.Dates.Skip(1).ToArray();
        int nDays = R.GetLength(0), nAssets = R.GetLength(1);
        var costRate = o.BpsPerSide / 10_000.0;
        var cashDaily = Math.Pow(1.0 + o.CashAnnual, 1.0 / o.Annualization) - 1.0;
        var rebal = o.DailyRebalance ? new HashSet<DateOnly>(dates) : MonthEnds(dates);
        DateOnly? firstDec = null;
        if (o.LiveFrom is { } lf)
        {
            var before = dates.Where(d => d <= lf).ToArray();
            if (before.Length == 0) throw new ArgumentException("live_from is before the first return date");
            firstDec = before[^1];
            rebal.Add(firstDec.Value);
        }

        double nav = 1.0, peak = 1.0;
        var h = new double[nAssets];                 // drifted weights as fractions of NAV (cash = 1 - sum)
        var live = false;
        var inCash = false;                          // decision state (blocks new rebalances while de-risked)
        DateOnly? cashUntil = null;
        var cooldownLeft = 0;
        double yearStartNav = 1.0;
        int curYear = 0;
        var pending = new List<(int At, double[] Target)>();
        var outDates = new List<DateOnly>();
        var outNav = new List<double>(); var outTurn = new List<double>(); var outCost = new List<double>(); var outCash = new List<bool>();
        var outHeld = new List<double[]>();
        var wRows = new List<(DateOnly, double[])>();
        var events = new List<string>();

        (double Traded, double Cost) Execute(int i, DateOnly t)
        {
            var due = pending.Where(p => p.At <= i).ToList();
            if (due.Count == 0) return (0.0, 0.0);
            pending = pending.Where(p => p.At > i).ToList();
            var target = due[^1].Target;             // the last due decision wins
            if (!live) { live = true; nav = 1.0; peak = 1.0; curYear = t.Year; yearStartNav = 1.0; }
            var traded = 0.0;
            for (var j = 0; j < nAssets; j++) traded += Math.Abs(target[j] - h[j]);
            var cost = costRate * traded;
            nav *= 1.0 - cost;
            if (h.Sum() < 1e-9 && target.Sum() > 1e-9) peak = nav;   // re-entry after a cash spell starts a new peak
            h = (double[])target.Clone();
            wRows.Add((t, (double[])target.Clone()));
            return (traded, cost);
        }

        for (var i = 0; i < nDays; i++)
        {
            var t = dates[i];
            if (live)
            {
                if (t.Year != curYear) { yearStartNav = nav; curYear = t.Year; }      // NAV at the previous year's last close
                var port = 0.0;
                var r = new double[nAssets];
                for (var j = 0; j < nAssets; j++) { r[j] = double.IsNaN(R[i, j]) ? 0.0 : R[i, j]; port += h[j] * r[j]; }
                port += (1.0 - h.Sum()) * cashDaily;
                nav *= 1.0 + port;
                for (var j = 0; j < nAssets; j++) h[j] = h[j] * (1.0 + r[j]) / (1.0 + port);
                peak = Math.Max(peak, nav);
            }

            var (traded, cost) = Execute(i, t);       // decisions taken earlier whose lag has elapsed

            var decided = false;
            // 1) forced de-risking, decided at close t on the executed NAV
            if (live && !inCash && o.Kill is { } kill)
            {
                var ddHit = kill.MaxDrawdown is { } md && nav / peak - 1.0 <= -md;
                var yrHit = kill.CalendarYearCap is { } cap && nav / yearStartNav - 1.0 <= -cap;
                if (ddHit || yrHit)
                {
                    pending.Clear();                  // a queued rebalance must not override the exit
                    pending.Add((i + o.Lag, new double[nAssets]));
                    inCash = true; cooldownLeft = kill.CooldownDays; decided = true;
                    cashUntil = yrHit ? new DateOnly(t.Year + 1, 1, 1) : null;
                    events.Add($"{t:yyyy-MM-dd} {(yrHit ? "calendar-year cap" : "drawdown")} -> cash");
                }
            }
            else if (inCash) cooldownLeft--;

            // 2) scheduled rebalance decision
            var canTrade = !inCash || (cooldownLeft <= 0 && (cashUntil is null || t >= cashUntil));
            var allowed = firstDec is null || t >= firstDec;
            if (!decided && rebal.Contains(t) && canTrade && allowed && i - o.Lookback + 1 >= 0)
            {
                var ok = new List<int>();
                for (var j = 0; j < nAssets; j++)
                {
                    var finite = true;
                    for (var k = i - o.Lookback + 1; k <= i; k++) if (!double.IsFinite(R[k, j])) { finite = false; break; }
                    if (finite) ok.Add(j);
                }
                if (ok.Count >= o.MinNames)
                {
                    var block = new double[o.Lookback, ok.Count];
                    for (var k = 0; k < o.Lookback; k++)
                        for (var c = 0; c < ok.Count; c++) block[k, c] = R[i - o.Lookback + 1 + k, ok[c]];
                    var w = Strategies.Weights(strategy, block, o.MaxWeight, o.Params);
                    if (w.Any(v => !double.IsFinite(v))) throw new InvalidOperationException($"{strategy} produced non-finite weights on {t:yyyy-MM-dd}");
                    var target = new double[nAssets];
                    for (var c = 0; c < ok.Count; c++) target[ok[c]] = w[c];
                    pending.Add((i + o.Lag, target));
                    if (inCash) { inCash = false; cashUntil = null; events.Add($"{t:yyyy-MM-dd} re-enter"); }
                }
            }
            if (o.Lag == 0)
            {
                var (t2, c2) = Execute(i, t);
                traded += t2; cost += c2;
            }
            if (live)
            {
                outDates.Add(t); outNav.Add(nav); outTurn.Add(traded); outCost.Add(cost); outCash.Add(h.Sum() < 1e-9);
                outHeld.Add((double[])h.Clone());
            }
        }

        return new WalkForwardResult
        {
            Dates = outDates.ToArray(), Nav = outNav.ToArray(), Turnover = outTurn.ToArray(), Cost = outCost.ToArray(),
            InCash = outCash.ToArray(), Weights = wRows, Events = events, Symbols = prices.Symbols, Held = outHeld.ToArray(),
        };
    }

    // Synthetic cash leg: (1 + annual) ^ (row / annualization) for each price row.
    public static double[] CashSeries(int rows, double cashAnnual, int annualization = 252) =>
        Enumerable.Range(0, rows).Select(i => Math.Pow(1.0 + cashAnnual, (double)i / annualization)).ToArray();

    // Fixed target weights, first traded at the close of `start`, then rebalanced at each month end (port of baselines.run_fixed_mix).
    // `prices` holds exactly the legs of `target` (same column order), already aligned and gap-filled by the caller.
    public static WalkForwardResult RunFixedMix(PriceTable prices, double[] target, DateOnly start, double bpsPerSide,
                                                bool dailyRebalance = false, DateOnly? end = null)
    {
        if (end is { } e && prices.Dates[^1] > e)
            throw new ArgumentException($"prices extend past the allowed end {e:yyyy-MM-dd}: truncate before calling");
        if (Math.Abs(target.Sum() - 1.0) > 1e-12) throw new ArgumentException("weights must sum to 1");
        int n = prices.Symbols.Length;
        var startRow = Array.IndexOf(prices.Dates, start);
        if (startRow < 0) throw new ArgumentException("start is not a price date");
        for (var i = startRow; i < prices.Dates.Length; i++)
            for (var j = 0; j < n; j++)
                if (double.IsNaN(prices.Px[i, j])) throw new ArgumentException("baseline legs need a price on every date from start");

        var rAll = SimpleReturns(prices.Px);                     // row k belongs to prices.Dates[k + 1]
        var firstRet = startRow - 1;                             // returns from `start` on (rets.loc[start:])
        if (firstRet < 0) throw new ArgumentException("start must have a previous price to form its return");
        var dates = prices.Dates.Skip(startRow).ToArray();
        var rebal = dailyRebalance ? new HashSet<DateOnly>(dates) : MonthEnds(dates);
        var costRate = bpsPerSide / 10_000.0;

        double nav = 1.0;
        var h = new double[n];
        var outNav = new double[dates.Length]; var outTurn = new double[dates.Length]; var outCost = new double[dates.Length];
        var outHeld = new double[dates.Length][];
        for (var i = 0; i < dates.Length; i++)
        {
            double traded = 0.0, cost = 0.0;
            if (i > 0)
            {
                var port = 0.0;
                for (var j = 0; j < n; j++) port += h[j] * rAll[firstRet + i, j];
                nav *= 1.0 + port;
                for (var j = 0; j < n; j++) h[j] = h[j] * (1.0 + rAll[firstRet + i, j]) / (1.0 + port);
            }
            if (i == 0 || rebal.Contains(dates[i]))
            {
                for (var j = 0; j < n; j++) traded += Math.Abs(target[j] - h[j]);
                cost = costRate * traded;
                nav *= 1.0 - cost;
                h = (double[])target.Clone();
            }
            outNav[i] = nav; outTurn[i] = traded; outCost[i] = cost; outHeld[i] = (double[])h.Clone();
        }
        return new WalkForwardResult
        {
            Dates = dates, Nav = outNav, Turnover = outTurn, Cost = outCost, InCash = new bool[dates.Length],
            Weights = new List<(DateOnly, double[])> { (dates[0], (double[])target.Clone()) }, Events = new List<string>(),
            Symbols = prices.Symbols, Held = outHeld,
        };
    }
}
