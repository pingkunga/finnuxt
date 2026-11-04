using Microsoft.EntityFrameworkCore;
using PortfolioTracker.Domain.Entities;

namespace PortfolioTracker.Application.Common.Interfaces;

public interface IApplicationDbContext
{
    DbSet<User> Users { get; }
    DbSet<Portfolio> Portfolios { get; }
    DbSet<Asset> Assets { get; }
    DbSet<Transaction> Transactions { get; }
    DbSet<Position> Positions { get; }
    DbSet<RefreshToken> RefreshTokens { get; }
    DbSet<PriceHistory> PriceHistory { get; }
    DbSet<GoldPurchase> GoldPurchases { get; }
    Task<int> SaveChangesAsync(CancellationToken cancellationToken);
}

public record PricePoint(DateOnly Date, decimal Close, decimal? AdjClose, string? Currency = null);

public interface IPriceHistoryFetcher
{
    Task<IReadOnlyList<PricePoint>> FetchAsync(string symbol, DateOnly from, DateOnly to, CancellationToken ct);
}

public interface ICurrentUserService
{
    Guid? UserId { get; }
}

public interface IPasswordHasher
{
    string Hash(string password);
    bool Verify(string password, string hash);
}

public interface IJwtService
{
    string CreateAccessToken(User user);
    int AccessTokenMinutes { get; }
}
