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
    Task<int> SaveChangesAsync(CancellationToken cancellationToken);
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
