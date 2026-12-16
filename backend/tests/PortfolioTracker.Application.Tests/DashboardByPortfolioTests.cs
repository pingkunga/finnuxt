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

    private static Position P(Asset a, DateOnly d, decimal mv, decimal? qty = null, decimal? avgCost = null) =>
        new() { Id = Guid.NewGuid(), AssetId = a.Id, UserId = a.UserId, AsOfDate = d, MarketValue = mv, Quantity = qty, TotalCost = qty * avgCost };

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

    [Fact]
    public async Task Cost_and_gain_cover_only_assets_with_a_cost_basis()
    {
        var db = TestDb.Create();
        var mixed = new Portfolio { Id = Guid.NewGuid(), Name = "Mixed" };
        var plain = new Portfolio { Id = Guid.NewGuid(), Name = "Plain" };
        var stock = A(mixed.Id, AssetCategory.StockPort);
        var deposit = A(mixed.Id, AssetCategory.Deposit);
        var bank = A(plain.Id, AssetCategory.Deposit);
        db.Portfolios.AddRange(mixed, plain);
        db.Assets.AddRange(stock, deposit, bank);
        var d = new DateOnly(2026, 10, 1);
        db.Positions.AddRange(
            P(stock, d, 3500m, qty: 100m, avgCost: 30m), // cost 3000, gain 500
            P(deposit, d, 1000m),                         // no cost: not counted in cost/gain
            P(bank, d, 200m));
        await db.SaveChangesAsync();

        var res = await new GetByPortfolioHandler(db).Handle(default);

        var m = res.Single(x => x.Name == "Mixed");
        Assert.Equal(4500m, m.Total);
        Assert.Equal((3000m, 500m, 16.67m), (m.Cost, m.Gain, m.GainPct));
        var p = res.Single(x => x.Name == "Plain");
        Assert.Equal((null, null, null), (p.Cost, p.Gain, p.GainPct));

        var sum = await new GetSummaryHandler(db).Handle(default);
        Assert.Equal((3000m, 500m, 16.67m), (sum.CostBasis, sum.UnrealizedGain, sum.UnrealizedGainPct));
    }

    [Fact]
    public async Task Chart_cost_counts_uncosted_assets_at_market_value()
    {
        var db = TestDb.Create();
        var pf = new Portfolio { Id = Guid.NewGuid(), Name = "Mixed" };
        var stock = A(pf.Id, AssetCategory.StockPort);
        var deposit = A(pf.Id, AssetCategory.Deposit);
        db.Portfolios.Add(pf);
        db.Assets.AddRange(stock, deposit);
        var d1 = new DateOnly(2026, 9, 1);
        var d2 = new DateOnly(2026, 10, 1);
        db.Positions.AddRange(
            P(stock, d1, 3200m, qty: 100m, avgCost: 30m),
            P(stock, d2, 3500m, qty: 100m, avgCost: 30m),
            P(deposit, d1, 1000m)); // carried forward to d2
        await db.SaveChangesAsync();

        var hist = await new GetHistoryHandler(db).Handle(default);
        Assert.Equal([(4200m, 4000m), (4500m, 4000m)], hist.Select(h => (h.NetWorth, h.CostBasis)));

        var alloc = await new GetAllocationHandler(db).Handle(default);
        Assert.Equal(3000m, alloc.Single(x => x.Category == "StockPort").Cost);
        Assert.Equal(1000m, alloc.Single(x => x.Category == "Deposit").Cost);

        var port = (await new GetByPortfolioHandler(db).Handle(default)).Single();
        Assert.Equal((4500m, 4000m), (port.Total, port.ChartCost));
        Assert.Equal(3000m, port.Cost); // card semantics unchanged: costed assets only
    }
}
