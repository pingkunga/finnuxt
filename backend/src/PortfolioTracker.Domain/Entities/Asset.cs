namespace PortfolioTracker.Domain.Entities;

public class Asset
{
    public Guid Id { get; set; }
    public Guid PortfolioId { get; set; }
    public Guid UserId { get; set; }
    public string Name { get; set; } = "";
    public string? Ticker { get; set; }
    public AssetCategory Category { get; set; }
    public AssetUnit Unit { get; set; } = AssetUnit.THB;
    public decimal? YieldRatePct { get; set; }
    public DateOnly? MaturityDate { get; set; }
    public string? Notes { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
}
