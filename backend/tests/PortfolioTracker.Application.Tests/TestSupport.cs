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
    public DbSet<GoldPurchase> GoldPurchases => Set<GoldPurchase>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<PriceHistory>().HasKey(x => new { x.Symbol, x.PriceDate });
        // Mirror AppDbContext: a gold receipt cascades with its Buy transaction.
        b.Entity<GoldPurchase>().HasOne<Transaction>().WithMany().HasForeignKey(x => x.TransactionId).OnDelete(DeleteBehavior.Cascade);
    }

    public static TestDb Create() =>
        new(new DbContextOptionsBuilder<TestDb>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
}

internal sealed class FakeClock(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;
    public override DateTimeOffset GetUtcNow() => Now;
}
