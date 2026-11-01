using PortfolioTracker.Domain.Entities;

namespace PortfolioTracker.Application.Common;

// Shared rule for "which market close applies to an entry date".
public static class PriceLookup
{
    // Phase 1 is THB-only: a USD close must never end up in a THB entry.
    public const string Currency = "THB";
    // Covers weekends and holidays: the last close on or before the date, at most this many days back.
    public const int MaxLookbackDays = 7;

    public static decimal? CloseOn(IReadOnlyList<PriceHistory> pricesAscending, DateOnly date) =>
        pricesAscending.LastOrDefault(p => p.PriceDate <= date && p.PriceDate >= date.AddDays(-MaxLookbackDays))?.Close;
}
