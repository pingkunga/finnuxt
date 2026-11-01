using System.Text.Json;
using PortfolioTracker.Application.Common.Exceptions;
using PortfolioTracker.Application.Common.Interfaces;

namespace PortfolioTracker.Infrastructure.Services;

// Unofficial, key-less Yahoo chart API. Needs a browser-like User-Agent (403 otherwise).
public class YahooPriceFetcher(HttpClient http) : IPriceHistoryFetcher
{
    public async Task<IReadOnlyList<PricePoint>> FetchAsync(string symbol, DateOnly from, DateOnly to, CancellationToken ct)
    {
        static long Unix(DateOnly d) => new DateTimeOffset(d.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).ToUnixTimeSeconds();
        var url = $"v8/finance/chart/{Uri.EscapeDataString(symbol)}?period1={Unix(from)}&period2={Unix(to.AddDays(1))}&interval=1d";

        using var res = await http.GetAsync(url, ct);
        res.EnsureSuccessStatusCode();
        return Parse(await res.Content.ReadAsStringAsync(ct));
    }

    public static IReadOnlyList<PricePoint> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var chart = doc.RootElement.GetProperty("chart");
        if (chart.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.Object)
            throw new ValidationException(err.TryGetProperty("description", out var d) ? d.GetString() ?? "Yahoo error" : "Yahoo error");

        if (!chart.TryGetProperty("result", out var results) || results.ValueKind != JsonValueKind.Array || results.GetArrayLength() == 0)
            return [];
        var result = results[0];
        if (!result.TryGetProperty("timestamp", out var stamps) || stamps.ValueKind != JsonValueKind.Array) return [];

        var tz = ResolveZone(result);
        string? currency = null;
        if (result.TryGetProperty("meta", out var meta) && meta.TryGetProperty("currency", out var cur) && cur.ValueKind == JsonValueKind.String)
            currency = cur.GetString()?.ToUpperInvariant();
        var indicators = result.GetProperty("indicators");
        var closes = indicators.GetProperty("quote")[0].GetProperty("close");
        JsonElement? adj = null;
        if (indicators.TryGetProperty("adjclose", out var a) && a.ValueKind == JsonValueKind.Array && a.GetArrayLength() > 0
            && a[0].TryGetProperty("adjclose", out var ac))
            adj = ac;

        var n = Math.Min(stamps.GetArrayLength(), closes.GetArrayLength());
        var points = new List<PricePoint>(n);
        for (var i = 0; i < n; i++)
        {
            if (closes[i].ValueKind != JsonValueKind.Number) continue; // non-trading day
            var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(
                DateTimeOffset.FromUnixTimeSeconds(stamps[i].GetInt64()).UtcDateTime, tz));
            decimal? adjClose = null;
            if (adj is { } arr && i < arr.GetArrayLength() && arr[i].ValueKind == JsonValueKind.Number)
                adjClose = arr[i].GetDecimal();
            points.Add(new PricePoint(date, closes[i].GetDecimal(), adjClose, currency));
        }
        return points;
    }

    private static TimeZoneInfo ResolveZone(JsonElement result)
    {
        if (result.TryGetProperty("meta", out var meta) && meta.TryGetProperty("exchangeTimezoneName", out var n)
            && n.GetString() is { Length: > 0 } name)
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(name); } catch (TimeZoneNotFoundException) { }
        }
        // Fixed UTC+7 fallback is fine for Thai symbols (no DST).
        return TimeZoneInfo.CreateCustomTimeZone("UTC+7", TimeSpan.FromHours(7), "UTC+7", "UTC+7");
    }
}
