namespace PortfolioTracker.Domain.Entities;

// Daily market price per Yahoo symbol. Public market data shared by all users: it has no user
// column and no query filter, so it must only be read via the symbol of the caller's own asset.
public class PriceHistory
{
    public string Symbol { get; set; } = "";
    public DateOnly PriceDate { get; set; }
    public decimal Close { get; set; }
    public decimal? AdjClose { get; set; }
    // ISO currency Yahoo reports for the symbol (null = unknown). Only THB is ever shown to users.
    public string? Currency { get; set; }
    public DateTimeOffset FetchedAt { get; set; }
}
