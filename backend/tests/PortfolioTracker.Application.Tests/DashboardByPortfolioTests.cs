using PortfolioTracker.Application.Features.Dashboard;
using PortfolioTracker.Domain.Entities;
using Xunit;

namespace PortfolioTracker.Application.Tests;

public class DashboardByPortfolioTests
{
    private static Asset A(Guid pid, AssetCategory cat, bool active = true) => new()
    {
        Id = Guid.NewGuid(), PortfolioId = pid, UserId = Guid.NewGuid(), Name = Guid.NewGuid().ToString("N"),
        Category = cat, IsActive = active
    };

    private static Position P(Asset a, DateOnly d, decimal mv) =>
        new() { Id = Guid.NewGuid(), AssetId = a.Id, UserId = a.UserId, AsOfDate = d, MarketValue = mv };

    [Fact]
    public async Task Groups_latest_values_by_account_then_category()
    {
        var db = TestDb.Create();
        var broker = new Portfolio { Id = Guid.NewGuid(), Name = "Broker" };
        var bank = new Portfolio { Id = Guid.NewGuid(), Name = "Bank" };
        var stockA = A(broker.Id, AssetCategory.StockPort);
        var stockB = A(broker.Id, AssetCategory.StockPort);
        var cash = A(broker.Id, AssetCategory.Deposit);
        var bankDep = A(bank.Id, AssetCategory.Deposit);
        var inactive = A(broker.Id, AssetCategory.StockPort, active: false);
        db.Portfolios.AddRange(broker, bank);
        db.Assets.AddRange(stockA, stockB, cash, bankDep, inactive);
        db.Positions.AddRange(
            P(stockA, new DateOnly(2026, 9, 1), 100m), P(stockA, new DateOnly(2026, 10, 1), 300m), // latest wins
            P(stockB, new DateOnly(2026, 10, 1), 200m),
            P(cash, new DateOnly(2026, 10, 1), 400m),
            P(bankDep, new DateOnly(2026, 10, 1), 700m),
            P(inactive, new DateOnly(2026, 10, 1), 9999m)); // inactive assets are excluded
        await db.SaveChangesAsync();

        var res = await new GetByPortfolioHandler(db).Handle(default);

        Assert.Equal(2, res.Count);
        var b = res[0];
        Assert.Equal("Broker", b.Name);
        Assert.Equal(900m, b.Total);
        Assert.Equal(56.25m, b.Pct);
        Assert.Equal([new CategoryAmount("StockPort", 500m), new CategoryAmount("Deposit", 400m)], b.Categories);
        Assert.Equal(("Bank", 700m, 43.75m), (res[1].Name, res[1].Total, res[1].Pct));
        Assert.Equal(1600m, res.Sum(x => x.Total));
    }

    [Fact]
    public async Task Accounts_without_value_are_left_out()
    {
        var db = TestDb.Create();
        var p = new Portfolio { Id = Guid.NewGuid(), Name = "Empty" };
        db.Portfolios.Add(p);
        db.Assets.Add(A(p.Id, AssetCategory.Deposit));
        await db.SaveChangesAsync();

        Assert.Empty(await new GetByPortfolioHandler(db).Handle(default));
    }
}
