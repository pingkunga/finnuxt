using Microsoft.EntityFrameworkCore;
using PortfolioTracker.Application.Common;
using PortfolioTracker.Application.Common.Exceptions;
using PortfolioTracker.Application.Common.Interfaces;
using PortfolioTracker.Application.Features.Lots;
using PortfolioTracker.Application.Features.Transactions;
using PortfolioTracker.Application.Features.UpdateEntry;
using PortfolioTracker.Domain.Entities;
using Xunit;

namespace PortfolioTracker.Application.Tests;

public class LotTests
{
    sealed class Me(Guid id) : ICurrentUserService { public Guid? UserId => id; }

    static readonly Guid UserId = Guid.NewGuid();

    static async Task<(TestDb db, Asset asset, SaveEntriesHandler save)> Setup(decimal? openQty = null, decimal? openCost = null, decimal? openTotal = null)
    {
        var db = TestDb.Create();
        var pf = new Portfolio { Id = Guid.NewGuid(), UserId = UserId, Name = "P", Type = PortfolioType.Broker };
        var asset = new Asset { Id = Guid.NewGuid(), PortfolioId = pf.Id, UserId = UserId, Name = "A", Category = AssetCategory.StockPort, Unit = AssetUnit.Share };
        db.Portfolios.Add(pf); db.Assets.Add(asset);
        if (openQty is not null)
            db.Positions.Add(new Position { Id = Guid.NewGuid(), AssetId = asset.Id, UserId = UserId, AsOfDate = new DateOnly(2026, 1, 1), Quantity = openQty, TotalCost = openTotal ?? openQty * openCost, Price = openCost, MarketValue = openQty.Value * (openCost ?? 0) });
        await db.SaveChangesAsync();
        return (db, asset, new SaveEntriesHandler(db, new Me(UserId)));
    }

    static EntryRow Trade(Asset a, string side, decimal qty, decimal price, decimal fee = 0, List<LotPick>? picks = null) =>
        new(a.Id, null, null, null, null, null, side, qty, price, fee, picks);

    static Task<SaveEntriesResponse> Save(SaveEntriesHandler h, DateOnly d, EntryRow r) =>
        h.Handle(new SaveEntriesRequest(d, [r]), CancellationToken.None);

    [Fact]
    public async Task Buy_adds_a_lot_and_weights_the_average_cost()
    {
        var (db, a, save) = await Setup(100, 50);
        var res = await Save(save, new DateOnly(2026, 2, 1), Trade(a, "Buy", 50, 60));
        Assert.Equal(1, res.Saved);

        var pos = await db.Positions.SingleAsync(p => p.AsOfDate == new DateOnly(2026, 2, 1));
        Assert.Equal(150, pos.Quantity);
        Assert.Equal(8000m, pos.TotalCost);
        Assert.Equal(60, pos.Price);
        var buy = await db.Transactions.SingleAsync(t => t.Type == TransactionType.Buy);
        Assert.Equal(3000, buy.Amount);
    }

    [Fact]
    public async Task Sell_consumes_opening_lot_first_and_keeps_average_cost()
    {
        var (db, a, save) = await Setup(100, 50);
        await Save(save, new DateOnly(2026, 2, 1), Trade(a, "Buy", 50, 60));
        var res = await Save(save, new DateOnly(2026, 3, 1), Trade(a, "Sell", 50, 58, 10));
        Assert.Equal(1, res.Saved);

        var sell = await db.Transactions.SingleAsync(t => t.Type == TransactionType.Sell);
        Assert.Equal(50 * 58 - 10, sell.Amount);
        Assert.Equal(50 * 58 - 10 - 50 * 50m, sell.RealizedGain); // FIFO took the opening lot @ 50
        var pos = await db.Positions.SingleAsync(p => p.AsOfDate == new DateOnly(2026, 3, 1));
        Assert.Equal(100, pos.Quantity);
        Assert.Equal(50 * 50m + 50 * 60m, pos.TotalCost);
    }

    [Fact]
    public async Task Specific_lot_sale_changes_the_average_cost()
    {
        var (db, a, save) = await Setup(100, 50);
        await Save(save, new DateOnly(2026, 2, 1), Trade(a, "Buy", 50, 60));
        var buyId = (await db.Transactions.SingleAsync(t => t.Type == TransactionType.Buy)).Id;

        await Save(save, new DateOnly(2026, 3, 1), Trade(a, "Sell", 50, 70, 0, [new LotPick(buyId, 50)]));
        var sell = await db.Transactions.SingleAsync(t => t.Type == TransactionType.Sell);
        Assert.Equal(50 * 70 - 50 * 60m, sell.RealizedGain);
        var pos = await db.Positions.SingleAsync(p => p.AsOfDate == new DateOnly(2026, 3, 1));
        Assert.Equal(100 * 50m, pos.TotalCost); // only the opening lot (100 @ 50) is left
    }

    // Fund ES-TSB: the broker's total cost (111,119.62) must survive a buy without per-unit rounding drift.
    [Fact]
    public async Task Total_cost_is_exact_after_a_fund_buy_with_a_sub_satang_fee()
    {
        var (db, a, save) = await Setup(5041.1346m, 22.0426m, openTotal: 111119.62m);
        var fee = 3000m - 133.8622m * 22.4111m; // 0.00084958
        var res = await Save(save, new DateOnly(2026, 2, 1), Trade(a, "Buy", 133.8622m, 22.4111m, fee));
        Assert.Equal(1, res.Saved);

        var pos = await db.Positions.SingleAsync(p => p.AsOfDate == new DateOnly(2026, 2, 1));
        Assert.Equal(5174.9968m, pos.Quantity);
        Assert.Equal(114119.62m, pos.TotalCost);
        var buy = await db.Transactions.SingleAsync(t => t.Type == TransactionType.Buy);
        Assert.Equal(3000m, buy.Amount);
    }

    [Fact]
    public async Task Quantity_only_edit_keeps_the_per_unit_cost()
    {
        var (db, a, save) = await Setup(100, 50);
        await Save(save, new DateOnly(2026, 2, 1), new EntryRow(a.Id, 120, null, 55, null, null));
        var pos = await db.Positions.SingleAsync(p => p.AsOfDate == new DateOnly(2026, 2, 1));
        Assert.Equal(6000m, pos.TotalCost);
    }

    [Fact]
    public async Task Selling_everything_leaves_the_cost_unknown()
    {
        var (db, a, save) = await Setup(10, 50);
        await Save(save, new DateOnly(2026, 2, 1), Trade(a, "Sell", 10, 60));
        var pos = await db.Positions.SingleAsync(p => p.AsOfDate == new DateOnly(2026, 2, 1));
        Assert.Equal(0, pos.Quantity);
        Assert.Null(pos.TotalCost); // unknown, not 0: a later quantity edit must not inherit a zero basis
    }

    [Fact]
    public async Task Selling_more_than_held_fails_the_row_and_writes_nothing()
    {
        var (db, a, save) = await Setup(10, 50);
        var res = await Save(save, new DateOnly(2026, 2, 1), Trade(a, "Sell", 11, 60));
        Assert.Equal(1, res.Failed);
        Assert.Contains("เกิน", res.Results[0].Error);
        Assert.Empty(db.Transactions);
    }

    [Fact]
    public async Task Trade_with_typed_quantity_is_rejected()
    {
        var (_, a, save) = await Setup(10, 50);
        var res = await Save(save, new DateOnly(2026, 2, 1), new EntryRow(a.Id, 99, null, null, null, null, "Buy", 1, 10));
        Assert.Equal(1, res.Failed);
    }

    [Fact]
    public async Task Cash_like_categories_do_not_support_trades()
    {
        var (db, a, save) = await Setup(1, 100);
        a.Category = AssetCategory.Deposit; await db.SaveChangesAsync();
        var res = await Save(save, new DateOnly(2026, 2, 1), Trade(a, "Buy", 1, 10));
        Assert.Equal(1, res.Failed);
    }

    [Fact]
    public async Task Backdated_trade_is_rejected()
    {
        var (_, a, save) = await Setup(10, 50);
        await Save(save, new DateOnly(2026, 3, 1), Trade(a, "Buy", 1, 10));
        var res = await Save(save, new DateOnly(2026, 2, 1), Trade(a, "Buy", 1, 10));
        Assert.Equal(1, res.Failed);
    }

    [Fact]
    public async Task Lots_endpoint_lists_remaining_lots()
    {
        var (db, a, save) = await Setup(100, 50);
        await Save(save, new DateOnly(2026, 2, 1), Trade(a, "Buy", 50, 60));
        await Save(save, new DateOnly(2026, 3, 1), Trade(a, "Sell", 120, 58));

        var lots = await new GetLotsHandler(db).Handle(a.Id, CancellationToken.None);
        Assert.Equal(30, lots.Held);
        var only = Assert.Single(lots.Lots);
        Assert.False(only.IsOpening);
        Assert.Equal(30, only.Remaining);
        Assert.Equal(60, only.UnitCost);
    }

    [Fact]
    public async Task Deleting_a_consumed_buy_is_blocked_but_deleting_the_sell_frees_it()
    {
        var (db, a, save) = await Setup(0, 0);
        await Save(save, new DateOnly(2026, 2, 1), Trade(a, "Buy", 10, 60));
        await Save(save, new DateOnly(2026, 3, 1), Trade(a, "Sell", 4, 70));
        var buy = await db.Transactions.SingleAsync(t => t.Type == TransactionType.Buy);
        var sell = await db.Transactions.SingleAsync(t => t.Type == TransactionType.Sell);
        var del = new DeleteTransactionHandler(db);

        await Assert.ThrowsAsync<ValidationException>(() => del.Handle(buy.Id, CancellationToken.None));
        await del.Handle(sell.Id, CancellationToken.None);
        await del.Handle(buy.Id, CancellationToken.None);
        Assert.Empty(db.Transactions.Where(t => t.Type == TransactionType.Buy || t.Type == TransactionType.Sell));
    }

    [Fact]
    public void Fifo_spans_lots_and_partially_consumes_the_last()
    {
        var lots = new List<Lot>
        {
            new(Guid.NewGuid(), new DateOnly(2024, 1, 1), 10, 10, 10),
            new(Guid.NewGuid(), new DateOnly(2025, 1, 1), 10, 20, 10),
            new(Guid.NewGuid(), new DateOnly(2026, 1, 1), 10, 30, 10)
        };
        var alloc = LotMath.AllocateFifo(lots, 25);
        Assert.Equal([10m, 10m, 5m], alloc.Select(x => x.Quantity));
        Assert.Equal(25 * 40m - (10 * 10m + 10 * 20m + 5 * 30m), LotMath.RealizedGain(25, 40, 0, alloc));
        Assert.Equal(5, LotMath.Held(LotMath.Apply(lots, alloc)));
    }

    [Fact]
    public async Task Trade_rows_have_calc_equal_to_total()
    {
        var (db, a, save) = await Setup(100, 50);
        await Save(save, new DateOnly(2026, 2, 1), Trade(a, "Buy", 50, 60));
        await Save(save, new DateOnly(2026, 3, 1), Trade(a, "Sell", 20, 70));
        foreach (var p in await db.Positions.Where(p => p.AsOfDate > new DateOnly(2026, 1, 1)).ToListAsync())
            Assert.Equal(p.TotalCost, p.CalcTotalCost);
    }

    [Fact]
    public async Task Typed_total_cost_is_flagged_as_adjusted_and_calc_stays_proportional()
    {
        var (db, a, save) = await Setup(100, 50);
        await Save(save, new DateOnly(2026, 2, 1), new EntryRow(a.Id, 120, 7000m, 55, null, null));
        var pos = await db.Positions.SingleAsync(p => p.AsOfDate == new DateOnly(2026, 2, 1));
        Assert.Equal(7000m, pos.TotalCost);
        Assert.Equal(6000m, pos.CalcTotalCost); // 5,000 scaled to 120 units

        var row = (await new GetGridHandler(db).Handle(false, CancellationToken.None)).Single();
        Assert.True(row.CostAdjusted);
        Assert.Equal(6000m, row.CalcTotalCost);
    }

    [Fact]
    public async Task Manual_cost_flows_forward_while_calc_stays_the_system_value()
    {
        var (db, a, save) = await Setup(100, 50);
        await Save(save, new DateOnly(2026, 2, 1), new EntryRow(a.Id, null, 7000m, 55, null, null));
        await Save(save, new DateOnly(2026, 3, 1), new EntryRow(a.Id, null, null, 60, null, null));
        var pos = await db.Positions.SingleAsync(p => p.AsOfDate == new DateOnly(2026, 3, 1));
        Assert.Equal(7000m, pos.TotalCost);       // the adjustment is still in force
        Assert.True(pos.IsCostManual);
        Assert.Equal(5000m, pos.CalcTotalCost);   // Auto would give the system value
    }

    [Fact]
    public async Task Auto_returns_the_system_value_and_Manual_restores_the_remembered_one()
    {
        var (db, a, save) = await Setup(100, 50);                                    // system 5000
        await Save(save, new DateOnly(2026, 2, 1), new EntryRow(a.Id, null, 7000m, 55, null, null));
        await Save(save, new DateOnly(2026, 3, 1), new EntryRow(a.Id, null, null, null, null, null, CostMode: "auto"));
        var auto = await db.Positions.SingleAsync(p => p.AsOfDate == new DateOnly(2026, 3, 1));
        Assert.False(auto.IsCostManual);
        Assert.Equal(5000m, auto.TotalCost);
        Assert.Equal(7000m, auto.ManualTotalCost);                                    // remembered
        Assert.Equal(50m, auto.AverageCost);

        await Save(save, new DateOnly(2026, 4, 1), new EntryRow(a.Id, null, null, null, null, null, CostMode: "manual"));
        var manual = await db.Positions.SingleAsync(p => p.AsOfDate == new DateOnly(2026, 4, 1));
        Assert.True(manual.IsCostManual);
        Assert.Equal(7000m, manual.TotalCost);
        Assert.Equal(70m, manual.AverageCost);
    }

    [Fact]
    public async Task Typing_an_average_cost_sets_the_total_and_keeps_the_typed_average()
    {
        var (db, a, save) = await Setup(100, 50);
        await Save(save, new DateOnly(2026, 2, 1), new EntryRow(a.Id, null, null, 55, null, null, AverageCost: 61.234567m));
        var pos = await db.Positions.SingleAsync(p => p.AsOfDate == new DateOnly(2026, 2, 1));
        Assert.True(pos.IsCostManual);
        Assert.Equal(6123.46m, pos.TotalCost);          // 100 x 61.234567, rounded to the satang
        Assert.Equal(61.234567m, pos.AverageCost);
        Assert.Equal(5000m, pos.CalcTotalCost);
    }

    [Fact]
    public async Task Typing_both_costs_or_an_average_without_quantity_is_refused()
    {
        var (db, a, save) = await Setup(100, 50);
        var both = await Save(save, new DateOnly(2026, 2, 1), new EntryRow(a.Id, null, 7000m, 55, null, null, AverageCost: 70m));
        Assert.Equal(1, both.Failed);

        var (_, empty, save2) = await Setup();
        var noQty = await Save(save2, new DateOnly(2026, 2, 1), new EntryRow(empty.Id, null, null, 55, 100m, null, AverageCost: 70m));
        Assert.Equal(1, noQty.Failed);
        Assert.Empty(await db.Positions.Where(p => p.AsOfDate == new DateOnly(2026, 2, 1)).ToListAsync());
    }

    [Fact]
    public async Task Manual_without_a_remembered_value_is_refused_and_a_trade_resets_to_auto()
    {
        var (db, a, save) = await Setup(100, 50);
        var res = await Save(save, new DateOnly(2026, 2, 1), new EntryRow(a.Id, null, null, null, null, null, CostMode: "manual"));
        Assert.Equal(1, res.Failed);

        await Save(save, new DateOnly(2026, 2, 1), new EntryRow(a.Id, null, 7000m, 55, null, null));
        await Save(save, new DateOnly(2026, 3, 1), Trade(a, "Buy", 10, 60));
        var pos = await db.Positions.SingleAsync(p => p.AsOfDate == new DateOnly(2026, 3, 1));
        Assert.False(pos.IsCostManual);
        Assert.Null(pos.ManualTotalCost);
        Assert.Equal(7600m, pos.TotalCost);             // built on the 7,000 that was in force + 600 paid
    }

    [Fact]
    public async Task Untouched_cost_is_not_adjusted()
    {
        var (db, a, save) = await Setup(100, 50);
        await Save(save, new DateOnly(2026, 2, 1), new EntryRow(a.Id, null, null, 55, null, null));
        var row = (await new GetGridHandler(db).Handle(false, CancellationToken.None)).Single();
        Assert.False(row.CostAdjusted);
        Assert.Equal(row.TotalCost, row.CalcTotalCost);
    }

    [Fact]
    public async Task Manual_cost_adjustment_survives_the_next_buy()
    {
        var (db, a, save) = await Setup(10, 100);                                   // 10 @ 100 = 1000
        await Save(save, new DateOnly(2026, 2, 1), Trade(a, "Buy", 10, 120));      // 2200
        await Save(save, new DateOnly(2026, 3, 1), new EntryRow(a.Id, null, 2000m, null, null, null)); // user adjusts to 2000
        await Save(save, new DateOnly(2026, 4, 1), Trade(a, "Buy", 5, 100));       // 2000 + 500
        var pos = await db.Positions.SingleAsync(p => p.AsOfDate == new DateOnly(2026, 4, 1));
        Assert.Equal(25m, pos.Quantity);
        Assert.Equal(2500m, pos.TotalCost);
    }

    [Fact]
    public async Task Manual_cost_adjustment_survives_the_next_sell()
    {
        var (db, a, save) = await Setup(10, 100);
        await Save(save, new DateOnly(2026, 2, 1), Trade(a, "Buy", 10, 120));
        await Save(save, new DateOnly(2026, 3, 1), new EntryRow(a.Id, null, 2000m, null, null, null));
        await Save(save, new DateOnly(2026, 4, 1), Trade(a, "Sell", 5, 130));      // FIFO takes 5 from the 100 lot = 500
        var pos = await db.Positions.SingleAsync(p => p.AsOfDate == new DateOnly(2026, 4, 1));
        Assert.Equal(15m, pos.Quantity);
        Assert.Equal(1500m, pos.TotalCost);
    }

    [Fact]
    public async Task Selling_everything_leaves_the_cost_unknown_and_a_later_quantity_does_not_inherit_zero()
    {
        var (db, a, save) = await Setup();
        await Save(save, new DateOnly(2026, 2, 1), Trade(a, "Buy", 10, 100));
        await Save(save, new DateOnly(2026, 3, 1), Trade(a, "Sell", 10, 120));
        var sold = await db.Positions.SingleAsync(p => p.AsOfDate == new DateOnly(2026, 3, 1));
        Assert.Equal(0m, sold.Quantity);
        Assert.Null(sold.TotalCost);

        await Save(save, new DateOnly(2026, 4, 1), new EntryRow(a.Id, 5m, null, 100m, null, null));
        var again = await db.Positions.SingleAsync(p => p.AsOfDate == new DateOnly(2026, 4, 1));
        Assert.Equal(5m, again.Quantity);
        Assert.Null(again.TotalCost);
        Assert.Null(again.CalcTotalCost);
    }

    [Fact]
    public async Task Saving_again_on_the_same_day_keeps_the_system_calculated_total()
    {
        var (db, a, save) = await Setup(100, 50);                                  // total 5000
        var day = new DateOnly(2026, 2, 1);
        await Save(save, day, new EntryRow(a.Id, null, 7000m, 55, null, null));   // user adjusts to 7000 (calc stays 5000)
        await Save(save, day, new EntryRow(a.Id, null, null, 58, null, null));    // same day, price only
        var pos = await db.Positions.SingleAsync(p => p.AsOfDate == day);
        Assert.Equal(7000m, pos.TotalCost);
        Assert.Equal(5000m, pos.CalcTotalCost);
    }
}
