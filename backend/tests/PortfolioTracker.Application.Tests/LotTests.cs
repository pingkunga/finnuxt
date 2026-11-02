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

    static async Task<(TestDb db, Asset asset, SaveEntriesHandler save)> Setup(decimal? openQty = null, decimal? openCost = null)
    {
        var db = TestDb.Create();
        var pf = new Portfolio { Id = Guid.NewGuid(), UserId = UserId, Name = "P", Type = PortfolioType.Broker };
        var asset = new Asset { Id = Guid.NewGuid(), PortfolioId = pf.Id, UserId = UserId, Name = "A", Category = AssetCategory.StockPort, Unit = AssetUnit.Share };
        db.Portfolios.Add(pf); db.Assets.Add(asset);
        if (openQty is not null)
            db.Positions.Add(new Position { Id = Guid.NewGuid(), AssetId = asset.Id, UserId = UserId, AsOfDate = new DateOnly(2026, 1, 1), Quantity = openQty, AverageCost = openCost, Price = openCost, MarketValue = openQty.Value * (openCost ?? 0) });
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
        Assert.Equal(8000m / 150, pos.AverageCost);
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
        Assert.Equal((50 * 50m + 50 * 60m) / 100, pos.AverageCost);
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
        Assert.Equal(50, pos.AverageCost); // only the opening lot is left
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
}
