namespace PortfolioTracker.Domain.Entities;

public class Transaction
{
    public Guid Id { get; set; }
    public Guid PortfolioId { get; set; }
    public Guid UserId { get; set; }
    public Guid? AssetId { get; set; }
    public DateOnly TxnDate { get; set; }
    public TransactionType Type { get; set; }
    public decimal? Quantity { get; set; }
    public decimal? Price { get; set; }
    public decimal Fee { get; set; }
    public decimal Amount { get; set; }
    public decimal? RealizedGain { get; set; }
    public Guid? TransferGroupId { get; set; }
    public string? Meta { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
