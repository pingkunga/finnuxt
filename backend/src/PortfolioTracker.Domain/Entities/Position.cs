namespace PortfolioTracker.Domain.Entities;

// Sparse daily summary per asset; current state = latest row per asset.
public class Position
{
    public Guid Id { get; set; }
    public Guid AssetId { get; set; }
    public Guid UserId { get; set; }
    public DateOnly AsOfDate { get; set; }
    public decimal? Quantity { get; set; }
    public decimal? AverageCost { get; set; }
    public decimal? Price { get; set; }
    public decimal MarketValue { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
