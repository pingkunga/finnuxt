using Microsoft.EntityFrameworkCore;
using PortfolioTracker.Application.Common;
using PortfolioTracker.Application.Common.Exceptions;
using PortfolioTracker.Application.Common.Interfaces;
using PortfolioTracker.Application.Features.Gold;
using PortfolioTracker.Application.Features.Transactions;
using PortfolioTracker.Application.Features.UpdateEntry;
using PortfolioTracker.Domain.Entities;
using Xunit;

namespace PortfolioTracker.Application.Tests;

public class GoldTests
{
    sealed class Me(Guid id) : ICurrentUserService { public Guid? UserId => id; }

    static readonly Guid UserId = Guid.NewGuid();

    static async Task<(TestDb db, Asset gold, AddGoldPurchaseHandler add)> Setup()
    {
        var db = TestDb.Create();
        var pf = new Portfolio { Id = Guid.NewGuid(), UserId = UserId, Name = "P", Type = PortfolioType.GoldShop };
        var gold = new Asset { Id = Guid.NewGuid(), PortfolioId = pf.Id, UserId = UserId, Name = "Gold", Category = AssetCategory.GoldSaving, Unit = AssetUnit.Gram };
        db.Portfolios.Add(pf); db.Assets.Add(gold);
        await db.SaveChangesAsync();
        var me = new Me(UserId);
        return (db, gold, new AddGoldPurchaseHandler(db, me, new SaveEntriesHandler(db, me)));
    }

    static GoldPurchaseRequest Req(Asset a, DateOnly d, decimal amount, decimal price, string? extRef = null) =>
        new(a.Id, d, amount, price, extRef);

    [Fact]
    public void Grams_formula_matches_statement()
    {
        Assert.Equal(0.8039m, GoldWeight.GramsFor(3500, 66370)); // 3500 / 66370 * 15.244
    }

    [Fact]
    public async Task Add_records_exact_amount_and_position()
    {
        var (db, a, add) = await Setup();
        var dto = await add.Handle(Req(a, new DateOnly(2026, 10, 2), 3500, 66370, "OB1"), CancellationToken.None);

        Assert.Equal(0.8039m, dto.Grams);
        var buy = await db.Transactions.SingleAsync(t => t.Type == TransactionType.Buy);
        Assert.Equal(3500m, buy.Amount); // exact, not qty*price rounding
        Assert.Equal(dto.TransactionId, buy.Id);
        var pos = await db.Positions.SingleAsync();
        Assert.Equal(0.8039m, pos.Quantity);
        Assert.Equal(3500m / 0.8039m, pos.AverageCost);
    }

    [Fact]
    public async Task Two_months_accumulate_with_weighted_average_cost()
    {
        var (db, a, add) = await Setup();
        await add.Handle(Req(a, new DateOnly(2026, 9, 2), 3500, 68000), CancellationToken.None);
        await add.Handle(Req(a, new DateOnly(2026, 10, 2), 3500, 66370), CancellationToken.None);

        var pos = await db.Positions.SingleAsync(p => p.AsOfDate == new DateOnly(2026, 10, 2));
        var g1 = GoldWeight.GramsFor(3500, 68000); var g2 = GoldWeight.GramsFor(3500, 66370);
        Assert.Equal(g1 + g2, pos.Quantity);
        Assert.Equal(7000m / (g1 + g2), pos.AverageCost);
    }

    [Fact]
    public async Task Duplicate_external_ref_is_rejected()
    {
        var (_, a, add) = await Setup();
        await add.Handle(Req(a, new DateOnly(2026, 10, 2), 3500, 66370, "OB1"), CancellationToken.None);
        await Assert.ThrowsAsync<ValidationException>(() =>
            add.Handle(Req(a, new DateOnly(2026, 10, 3), 3500, 66370, "OB1"), CancellationToken.None));
    }

    [Fact]
    public async Task Non_gold_asset_is_rejected()
    {
        var (db, a, add) = await Setup();
        a.Category = AssetCategory.StockPort;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ValidationException>(() =>
            add.Handle(Req(a, new DateOnly(2026, 10, 2), 3500, 66370), CancellationToken.None));
    }

    [Fact]
    public async Task Backdated_purchase_is_rejected_and_saves_nothing()
    {
        var (db, a, add) = await Setup();
        await add.Handle(Req(a, new DateOnly(2026, 10, 2), 3500, 66370), CancellationToken.None);
        await Assert.ThrowsAsync<ValidationException>(() =>
            add.Handle(Req(a, new DateOnly(2026, 9, 2), 3500, 68000), CancellationToken.None));
        Assert.Equal(1, await db.GoldPurchases.CountAsync());
    }

    static UpdateGoldPurchaseHandler Updater(TestDb db, AddGoldPurchaseHandler add) => new(db, add, new DeleteTransactionHandler(db));

    [Fact]
    public async Task Update_replaces_lot_price_and_recomputes_position()
    {
        var (db, a, add) = await Setup();
        var d = new DateOnly(2026, 10, 2);
        var dto = await add.Handle(Req(a, d, 3500, 66370, "OB1"), CancellationToken.None);

        var upd = await Updater(db, add).Handle(dto.Id, Req(a, d, 3500, 67000, "OB1"), CancellationToken.None);

        Assert.Equal(GoldWeight.GramsFor(3500, 67000), upd.Grams);
        Assert.Equal(67000m, upd.PricePerBaht);
        Assert.Single(await db.GoldPurchases.ToListAsync());
        Assert.Single(await db.Transactions.Where(t => t.Type == TransactionType.Buy).ToListAsync());
        var pos = await db.Positions.SingleAsync();
        Assert.Equal(upd.Grams, pos.Quantity); // not doubled
    }

    [Fact]
    public async Task Update_with_duplicate_ref_of_another_lot_is_rejected_and_keeps_original()
    {
        var (db, a, add) = await Setup();
        await add.Handle(Req(a, new DateOnly(2026, 9, 2), 3500, 68000, "OB1"), CancellationToken.None);
        var second = await add.Handle(Req(a, new DateOnly(2026, 10, 2), 3500, 66370, "OB2"), CancellationToken.None);

        await Assert.ThrowsAsync<ValidationException>(() =>
            Updater(db, add).Handle(second.Id, Req(a, new DateOnly(2026, 10, 2), 3500, 66370, "OB1"), CancellationToken.None));
        Assert.Equal(2, await db.GoldPurchases.CountAsync());
    }

    [Fact]
    public async Task Update_of_non_latest_lot_is_rejected_and_keeps_it()
    {
        var (db, a, add) = await Setup();
        var first = await add.Handle(Req(a, new DateOnly(2026, 9, 2), 3500, 68000), CancellationToken.None);
        await add.Handle(Req(a, new DateOnly(2026, 10, 2), 3500, 66370), CancellationToken.None);

        await Assert.ThrowsAsync<ValidationException>(() =>
            Updater(db, add).Handle(first.Id, Req(a, new DateOnly(2026, 9, 2), 3500, 69000), CancellationToken.None));
        Assert.Equal(2, await db.GoldPurchases.CountAsync());
        Assert.Equal(2, await db.Transactions.CountAsync(t => t.Type == TransactionType.Buy));
    }

    [Fact]
    public async Task Delete_removes_receipt_and_buy_transaction()
    {
        var (db, a, add) = await Setup();
        var dto = await add.Handle(Req(a, new DateOnly(2026, 10, 2), 3500, 66370), CancellationToken.None);

        var del = new DeleteGoldPurchaseHandler(db, new DeleteTransactionHandler(db));
        await del.Handle(dto.Id, CancellationToken.None);

        Assert.Empty(await db.Transactions.Where(t => t.Type == TransactionType.Buy).ToListAsync());
        Assert.Empty(await db.GoldPurchases.ToListAsync()); // InMemory honours the cascade
    }
}
