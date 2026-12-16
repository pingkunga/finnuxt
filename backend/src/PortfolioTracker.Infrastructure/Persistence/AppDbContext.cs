using Microsoft.EntityFrameworkCore;
using PortfolioTracker.Application.Common.Interfaces;
using PortfolioTracker.Domain.Entities;

namespace PortfolioTracker.Infrastructure.Persistence;

public class AppDbContext(DbContextOptions<AppDbContext> options, ICurrentUserService currentUserService)
    : DbContext(options), IApplicationDbContext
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
        b.Entity<User>(e =>
        {
            e.ToTable("users");
            e.HasIndex(x => x.Email).IsUnique();
            e.Property(x => x.BaseCurrency).HasMaxLength(3).IsFixedLength();
        });

        b.Entity<RefreshToken>(e =>
        {
            e.ToTable("refresh_tokens");
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasIndex(x => x.UserId);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Portfolio>(e =>
        {
            e.ToTable("portfolios");
            e.Property(x => x.Type).HasConversion<string>();
            e.HasIndex(x => new { x.UserId, x.Name }).IsUnique();
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        // Shared market data: deliberately no user column and no query filter (see PriceHistory.cs).
        b.Entity<PriceHistory>(e =>
        {
            e.ToTable("price_history");
            e.HasKey(x => new { x.Symbol, x.PriceDate });
            e.Property(x => x.Symbol).HasMaxLength(20);
            e.Property(x => x.Close).HasPrecision(18, 6);
            e.Property(x => x.AdjClose).HasPrecision(18, 6);
            e.Property(x => x.Currency).HasMaxLength(3);
        });

        b.Entity<Asset>(e =>
        {
            e.ToTable("assets");
            e.Property(x => x.Category).HasConversion<string>();
            e.Property(x => x.Unit).HasConversion<string>();
            e.Property(x => x.YieldRatePct).HasPrecision(6, 3);
            e.HasIndex(x => new { x.PortfolioId, x.Name }).IsUnique();
            e.HasIndex(x => x.UserId);
            e.HasOne<Portfolio>().WithMany().HasForeignKey(x => x.PortfolioId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Transaction>(e =>
        {
            e.ToTable("transactions");
            e.Property(x => x.Type).HasConversion<string>();
            e.Property(x => x.Quantity).HasPrecision(24, 10);
            e.Property(x => x.Price).HasPrecision(18, 6);
            e.Property(x => x.Fee).HasPrecision(18, 2);
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.RealizedGain).HasPrecision(18, 2);
            e.Property(x => x.Meta).HasColumnType("jsonb");
            e.HasIndex(x => new { x.AssetId, x.TxnDate });
            e.HasOne<Asset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Portfolio>().WithMany().HasForeignKey(x => x.PortfolioId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Position>(e =>
        {
            e.ToTable("positions");
            e.Property(x => x.Quantity).HasPrecision(24, 10);
            e.Property(x => x.TotalCost).HasPrecision(18, 2);
            e.Property(x => x.CalcTotalCost).HasPrecision(18, 2);
            e.Property(x => x.ManualTotalCost).HasPrecision(18, 2);
            e.Property(x => x.AverageCost).HasPrecision(18, 6);
            e.Property(x => x.Price).HasPrecision(18, 6);
            e.Property(x => x.MarketValue).HasPrecision(18, 2);
            e.HasIndex(x => new { x.AssetId, x.AsOfDate }).IsUnique();
            e.HasOne<Asset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<GoldPurchase>(e =>
        {
            e.ToTable("gold_purchases");
            e.Property(x => x.AmountPaid).HasPrecision(18, 2);
            e.Property(x => x.PricePerBaht).HasPrecision(18, 2);
            e.Property(x => x.Grams).HasPrecision(18, 4);
            e.Property(x => x.ExternalRef).HasMaxLength(100);
            e.HasIndex(x => new { x.UserId, x.AssetId, x.PurchaseDate });
            e.HasIndex(x => new { x.UserId, x.ExternalRef }).IsUnique().HasFilter("external_ref IS NOT NULL");
            e.HasOne<Asset>().WithMany().HasForeignKey(x => x.AssetId).OnDelete(DeleteBehavior.Cascade);
            // Receipt follows its Buy transaction: deleting the transaction (history screen) removes the receipt too.
            e.HasOne<Transaction>().WithMany().HasForeignKey(x => x.TransactionId).OnDelete(DeleteBehavior.Cascade);
        });

        // User-scoped filters MUST live here and reference the context's own
        // currentUserService field: EF re-evaluates it per request only as a
        // member access on the DbContext instance (see AGENTS.md, 2026-07-29 leak).
        b.Entity<Portfolio>().HasQueryFilter(x => x.UserId == currentUserService.UserId);
        b.Entity<Asset>().HasQueryFilter(x => x.UserId == currentUserService.UserId);
        b.Entity<Transaction>().HasQueryFilter(x => x.UserId == currentUserService.UserId);
        b.Entity<Position>().HasQueryFilter(x => x.UserId == currentUserService.UserId);
        b.Entity<GoldPurchase>().HasQueryFilter(x => x.UserId == currentUserService.UserId);
    }
}
