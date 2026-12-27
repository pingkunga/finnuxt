using PortfolioTracker.Application.Common.Finance;
using PortfolioTracker.Application.Features.Risk;

namespace PortfolioTracker.Application.Features.Research;

// Turns price_history rows into the wide table the walk-forward engine reads, with the same preparation as the Python research
// (backend_py/scripts/clean_prices.py, quant_py/loader.py), in the same ORDER: drop filled holidays (every symbol flat) using the
// equities only, THEN apply the coverage rule. (The /risk page applies them the other way round; it is left as it is.)
public static class ResearchData
{
    public sealed record EquityTable(PriceTable Table, List<ExcludedAsset> Excluded, List<DateOnly> DroppedDays, DateOnly? WindowStart);

    // rows: (symbol, date, adj close) already limited to the caller's held tickers and to date <= `to`. tickers: sorted ordinal.
    public static EquityTable BuildEquityTable(IReadOnlyList<string> tickers, IEnumerable<(string Symbol, DateOnly Date, double Price)> rows,
                                               DateOnly? from, ResearchOptions o)
    {
        var series = tickers.ToDictionary(t => t, _ => new Dictionary<DateOnly, double>(), StringComparer.OrdinalIgnoreCase);
        foreach (var (symbol, date, price) in rows)
            if (series.TryGetValue(symbol, out var s) && (from is null || date >= from)) s[date] = price;
        var all = series.Values.SelectMany(s => s.Keys).Distinct().OrderBy(d => d).ToList();
        if (all.Count == 0) return new EquityTable(new PriceTable([], [], new double[0, 0]), [], [], null);

        // 1) drop filled days: a date on which every symbol that has a price on it and on the previous row is unchanged.
        var dates = new List<DateOnly>();
        var dropped = new List<DateOnly>();
        for (var i = 0; i < all.Count; i++)
        {
            if (i > 0 && tickers.Count >= o.HolidayRuleMinSymbols)
            {
                int moved = 0, observed = 0;
                foreach (var s in series.Values)
                    if (s.TryGetValue(all[i], out var p1) && s.TryGetValue(all[i - 1], out var p0)) { observed++; if (p1 != p0) moved++; }
                if (observed > 0 && moved == 0) { dropped.Add(all[i]); continue; }
            }
            dates.Add(all[i]);
        }

        // 2) coverage rule over [start, end]: first price <= start + tol, last price >= end - tol, >= MinCoverage of the window's dates.
        var start = from ?? dates[0];
        var end = dates[^1];
        var tol = o.CoverageToleranceDays;
        var win = dates.Where(d => d >= start.AddDays(-tol) && d <= end).ToList();
        var excluded = new List<ExcludedAsset>();
        var included = new List<string>();
        foreach (var t in tickers)
        {
            var s = series[t];
            if (s.Count == 0) { excluded.Add(new ExcludedAsset(t, "no price history")); continue; }
            var first = s.Keys.Min(); var last = s.Keys.Max();
            var cov = win.Count == 0 ? 0.0 : (double)win.Count(d => s.ContainsKey(d)) / win.Count;
            var problems = new List<string>();
            if (first > start.AddDays(tol)) problems.Add($"price history starts {first:yyyy-MM-dd}, after the required start {start:yyyy-MM-dd}");
            if (last < end.AddDays(-tol)) problems.Add($"price history ends {last:yyyy-MM-dd}, before the required end {end:yyyy-MM-dd}");
            if (problems.Count == 0 && cov < o.MinCoverage) problems.Add($"only {cov:P0} of the window has prices");
            if (problems.Count == 0) included.Add(t); else excluded.Add(new ExcludedAsset(t, string.Join("; ", problems)));
        }

        var px = new double[dates.Count, included.Count];
        for (var i = 0; i < dates.Count; i++)
            for (var j = 0; j < included.Count; j++)
                px[i, j] = series[included[j]].TryGetValue(dates[i], out var v) ? v : double.NaN;
        return new EquityTable(new PriceTable(dates.ToArray(), included.ToArray(), px), excluded, dropped, start);
    }

    // The last value on or before each date (carried forward, never back-filled). Problem is set when the series is unusable: no prices,
    // or its last real price is more than `maxStaleDays` before the last date (carry-forward would silently flat-line it).
    public static (double[] Values, string? Problem) AlignCarryForward(IReadOnlyList<DateOnly> dates, IEnumerable<(DateOnly Date, double Price)> rows,
                                                                       string symbol, int maxStaleDays)
    {
        var sorted = rows.Where(r => dates.Count > 0 && r.Date <= dates[^1]).OrderBy(r => r.Date).ToList();
        var values = new double[dates.Count];
        if (sorted.Count == 0) { Array.Fill(values, double.NaN); return (values, $"no {symbol} prices in the window"); }
        var k = 0; var cur = double.NaN;
        for (var i = 0; i < dates.Count; i++)
        {
            while (k < sorted.Count && sorted[k].Date <= dates[i]) cur = sorted[k++].Price;
            values[i] = cur;
        }
        var lastReal = sorted[^1].Date;
        var problem = lastReal < dates[^1].AddDays(-maxStaleDays)
            ? $"latest {symbol} price is {lastReal:yyyy-MM-dd}, more than {maxStaleDays} days before {dates[^1]:yyyy-MM-dd}" : null;
        return (values, problem);
    }
}
