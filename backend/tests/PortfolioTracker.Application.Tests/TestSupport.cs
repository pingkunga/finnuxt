using Microsoft.EntityFrameworkCore;
using PortfolioTracker.Application.Common.Interfaces;
using PortfolioTracker.Domain.Entities;

namespace PortfolioTracker.Application.Tests;

// EF InMemory stand-in for AppDbContext. It has no user query filters (those live in AppDbContext).
internal sealed class TestDb(DbContextOptions<TestDb> o) : DbContext(o), IApplicationDbContext
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Portfolio> Portfolios => Set<Portfolio>();
    public DbSet<Asset> Assets => Set<Asset>();
    public DbSet<Transaction> Transactions => Set<Transaction>();
    public DbSet<Position> Positions => Set<Position>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<PriceHistory> PriceHistory => Set<PriceHistory>();

    protected override void OnModelCreating(ModelBuilder b) =>
        b.Entity<PriceHistory>().HasKey(x => new { x.Symbol, x.PriceDate });

    public static TestDb Create() =>
        new(new DbContextOptionsBuilder<TestDb>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
}

internal sealed class FakeClock(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;
    public override DateTimeOffset GetUtcNow() => Now;
}
