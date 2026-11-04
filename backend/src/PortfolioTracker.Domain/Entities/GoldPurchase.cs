namespace PortfolioTracker.Domain.Entities;

// Receipt for one gold-savings purchase. The Buy Transaction + Position remain the financial source of truth;
// this row keeps what a transaction cannot: amount paid, price per baht-weight, order reference.
public class GoldPurchase
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid AssetId { get; set; }
    public Guid TransactionId { get; set; }
    public DateOnly PurchaseDate { get; set; }
    public decimal AmountPaid { get; set; }
    public decimal PricePerBaht { get; set; }
    public decimal Grams { get; set; }
    public string? ExternalRef { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
