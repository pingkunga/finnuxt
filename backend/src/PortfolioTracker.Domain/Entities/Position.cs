namespace PortfolioTracker.Domain.Entities;

// Sparse daily summary per asset; current state = latest row per asset.
public class Position
{
    public Guid Id { get; set; }
    public Guid AssetId { get; set; }
    public Guid UserId { get; set; }
    public DateOnly AsOfDate { get; set; }
    public decimal? Quantity { get; set; }
    // Effective cost basis in THB (what everything else reads): IsCostManual ? ManualTotalCost : CalcTotalCost.
    public decimal? TotalCost { get; set; }
    // Effective cost per unit, kept in step with TotalCost (= TotalCost / Quantity, or the average the user typed).
    public decimal? AverageCost { get; set; }
    // What the system derived for this row (lots / carry-forward scaled by quantity).
    public decimal? CalcTotalCost { get; set; }
    // The user's own total, remembered even while the row is switched back to Auto so Manual can restore it.
    public decimal? ManualTotalCost { get; set; }
    // true = the user's value is in force (shown as "Adjusted"); false = the system value (Auto).
    public bool IsCostManual { get; set; }
    public decimal? Price { get; set; }
    public decimal MarketValue { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
