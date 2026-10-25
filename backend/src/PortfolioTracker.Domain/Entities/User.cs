namespace PortfolioTracker.Domain.Entities;

public class User
{
    public Guid Id { get; set; }
    public string Email { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string BaseCurrency { get; set; } = "THB";
    public DateTimeOffset CreatedAt { get; set; }
}
