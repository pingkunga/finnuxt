using Microsoft.EntityFrameworkCore;
using PortfolioTracker.Application.Common.Exceptions;
using PortfolioTracker.Application.Common.Interfaces;
using PortfolioTracker.Application.Features.Gold;
using PortfolioTracker.Application.Features.Transactions;
using PortfolioTracker.Application.Features.UpdateEntry;
using PortfolioTracker.Domain.Entities;
using Xunit;

namespace PortfolioTracker.Application.Tests;

// A Buy/Sell can be settled against a cash/deposit account: paired Withdraw/Deposit txn + balance move.
public class CashLegTests
{
    sealed class Me(Guid id) : ICurrentUserService { public Guid? UserId => id; }

    static readonly Guid UserId = Guid.NewGuid();
    static readonly DateOnly Open = new(2026, 1, 1);

    static async Task<(TestDb db, Asset stock, Asset cash, SaveEntriesHandler save)> Setup(decimal cashBalance = 10000m)
    {
        var db = TestDb.Create();
        var pf = new Portfolio { Id = Guid.NewGuid(), UserId = UserId, Name = "P", Type = PortfolioType.Broker };
        var stock = new Asset { Id = Guid.NewGuid(), PortfolioId = pf.Id, UserId = UserId, Name = "S", Category = AssetCategory.StockPort, Unit = AssetUnit.Share };
        var cash = new Asset { Id = Guid.NewGuid(), PortfolioId = pf.Id, UserId = UserId, Name = "Cash", Category = AssetCategory.PortCash, Unit = AssetUnit.THB };
        db.Portfolios.Add(pf); db.Assets.AddRange(stock, cash);
        db.Positions.Add(new Position { Id = Guid.NewGuid(), AssetId = cash.Id, UserId = UserId, AsOfDate = Open, MarketValue = cashBalance });
        await db.SaveChangesAsync();
        return (db, stock, cash, new SaveEntriesHandler(db, new Me(UserId)));
    }

    static EntryRow Trade(Asset a, string side, decimal qty, decimal price, Guid? cashId, decimal fee = 0) =>
        new(a.Id, null, null, null, null, null, side, qty, price, fee, null, null, cashId);

    static Task<SaveEntriesResponse> Save(SaveEntriesHandler h, DateOnly d, params EntryRow[] rows) =>
        h.Handle(new SaveEntriesRequest(d, [.. rows]), CancellationToken.None);

    static Task<Position> CashOn(TestDb db, Asset cash, DateOnly d) => db.Positions.SingleAsync(p => p.AssetId == cash.Id && p.AsOfDate == d);

    [Fact]
    public async Task Buy_withdraws_the_cost_including_fee_from_the_cash_account()
    {
        var (db, s, cash, save) = await Setup();
        var res = await Save(save, new DateOnly(2026, 2, 1), Trade(s, "Buy", 10, 100, cash.Id, fee: 5));
        Assert.Equal(1, res.Saved);
        Assert.Null(res.Warnings);

        Assert.Equal(10000m - 1005m, (await CashOn(db, cash, new DateOnly(2026, 2, 1))).MarketValue);
        var leg = await db.Transactions.SingleAsync(t => t.Type == TransactionType.Withdraw);
        var buy = await db.Transactions.SingleAsync(t => t.Type == TransactionType.Buy);
        Assert.Equal(cash.Id, leg.AssetId);
        Assert.Equal(1005m, leg.Amount);
        Assert.NotNull(buy.TransferGroupId);
        Assert.Equal(buy.TransferGroupId, leg.TransferGroupId);
    }

    [Fact]
    public async Task Sell_deposits_the_net_proceeds()
    {
        var (db, s, cash, save) = await Setup();
        await Save(save, new DateOnly(2026, 2, 1), Trade(s, "Buy", 10, 100, null));
        await Save(save, new DateOnly(2026, 3, 1), Trade(s, "Sell", 4, 120, cash.Id, fee: 10));

        Assert.Equal(10000m + 470m, (await CashOn(db, cash, new DateOnly(2026, 3, 1))).MarketValue);
        var leg = await db.Transactions.SingleAsync(t => t.Type == TransactionType.Deposit);
        Assert.Equal(470m, leg.Amount);
    }

    [Fact]
    public async Task Without_a_cash_account_nothing_else_changes()
    {
        var (db, s, cash, save) = await Setup();
        await Save(save, new DateOnly(2026, 2, 1), Trade(s, "Buy", 10, 100, null));
        Assert.Empty(await db.Transactions.Where(t => t.Type == TransactionType.Withdraw).ToListAsync());
        Assert.Single(await db.Positions.Where(p => p.AssetId == cash.Id).ToListAsync());
    }

    [Fact]
    public async Task Negative_balance_is_allowed_but_warned()
    {
        var (db, s, cash, save) = await Setup(500m);
        var res = await Save(save, new DateOnly(2026, 2, 1), Trade(s, "Buy", 10, 100, cash.Id));
        Assert.Equal(1, res.Saved);
        Assert.Single(res.Warnings!);
        Assert.Equal(-500m, (await CashOn(db, cash, new DateOnly(2026, 2, 1))).MarketValue);
    }

    [Fact]
    public async Task Two_trades_on_the_same_day_accumulate_on_the_cash_account()
    {
        var (db, s, cash, save) = await Setup();
        await Save(save, new DateOnly(2026, 2, 1), Trade(s, "Buy", 10, 100, cash.Id));
        await Save(save, new DateOnly(2026, 2, 1), Trade(s, "Buy", 5, 100, cash.Id));
        Assert.Equal(10000m - 1500m, (await CashOn(db, cash, new DateOnly(2026, 2, 1))).MarketValue);
        Assert.Equal(2, await db.Transactions.CountAsync(t => t.Type == TransactionType.Withdraw));
    }

    [Fact]
    public async Task A_non_cash_account_is_rejected_and_nothing_is_saved()
    {
        var (db, s, cash, save) = await Setup();
        var other = new Asset { Id = Guid.NewGuid(), PortfolioId = s.PortfolioId, UserId = UserId, Name = "Other", Category = AssetCategory.StockPort, Unit = AssetUnit.Share };
        db.Assets.Add(other); await db.SaveChangesAsync();

        var res = await Save(save, new DateOnly(2026, 2, 1), Trade(s, "Buy", 10, 100, other.Id));
        Assert.Equal(1, res.Failed);
        Assert.Empty(await db.Transactions.ToListAsync());
    }

    [Fact]
    public async Task Typing_the_cash_balance_in_the_same_save_is_rejected()
    {
        var (db, s, cash, save) = await Setup();
        var res = await Save(save, new DateOnly(2026, 2, 1),
            Trade(s, "Buy", 10, 100, cash.Id),
            new EntryRow(cash.Id, null, null, null, 9000m, null));
        Assert.Equal(1, res.Failed); // the trade row fails; the cash row itself still saves
        Assert.Empty(await db.Transactions.Where(t => t.Type == TransactionType.Buy).ToListAsync());
    }

    [Fact]
    public async Task Deleting_the_buy_restores_the_cash_balance_and_removes_the_leg()
    {
        var (db, s, cash, save) = await Setup();
        await Save(save, new DateOnly(2026, 2, 1), Trade(s, "Buy", 10, 100, cash.Id));
        var buy = await db.Transactions.SingleAsync(t => t.Type == TransactionType.Buy);

        await new DeleteTransactionHandler(db).Handle(buy.Id, CancellationToken.None);

        Assert.Equal(10000m, (await CashOn(db, cash, new DateOnly(2026, 2, 1))).MarketValue);
        Assert.Empty(await db.Transactions.Where(t => t.Type == TransactionType.Withdraw || t.Type == TransactionType.Buy).ToListAsync());
    }

    [Fact]
    public async Task Deleting_a_cash_settled_buy_also_removes_the_assets_position_for_that_day()
    {
        var (db, s, cash, save) = await Setup();
        await Save(save, new DateOnly(2026, 2, 1), Trade(s, "Buy", 10, 100, cash.Id));
        var buy = await db.Transactions.SingleAsync(t => t.Type == TransactionType.Buy);

        await new DeleteTransactionHandler(db).Handle(buy.Id, CancellationToken.None);

        // Cash is given back, so the 10 shares must not stay behind (otherwise net worth counts both).
        Assert.Empty(await db.Positions.Where(p => p.AssetId == s.Id).ToListAsync());
        Assert.Empty(await db.Transactions.Where(t => t.AssetId == s.Id).ToListAsync());
        Assert.Equal(10000m, (await CashOn(db, cash, new DateOnly(2026, 2, 1))).MarketValue);
    }

    [Fact]
    public async Task Deleting_the_cash_leg_deletes_the_whole_trade()
    {
        var (db, s, cash, save) = await Setup();
        await Save(save, new DateOnly(2026, 2, 1), Trade(s, "Buy", 10, 100, cash.Id));
        var leg = await db.Transactions.SingleAsync(t => t.Type == TransactionType.Withdraw);

        await new DeleteTransactionHandler(db).Handle(leg.Id, CancellationToken.None);

        Assert.Equal(10000m, (await CashOn(db, cash, new DateOnly(2026, 2, 1))).MarketValue);
        Assert.Empty(await db.Transactions.Where(t => t.Type == TransactionType.Buy).ToListAsync());
    }

    [Fact]
    public async Task Gold_purchase_pays_from_cash_and_edit_keeps_the_leg_in_sync()
    {
        var (db, _, cash, save) = await Setup();
        var gold = new Asset { Id = Guid.NewGuid(), PortfolioId = cash.PortfolioId, UserId = UserId, Name = "Gold", Category = AssetCategory.GoldSaving, Unit = AssetUnit.Gram };
        db.Assets.Add(gold); await db.SaveChangesAsync();
        var me = new Me(UserId);
        var add = new AddGoldPurchaseHandler(db, me, save);
        var del = new DeleteTransactionHandler(db);
        var update = new UpdateGoldPurchaseHandler(db, add, del);
        var day = new DateOnly(2026, 2, 1);

        var dto = await add.Handle(new GoldPurchaseRequest(gold.Id, day, 3500, 66370, null, null, cash.Id), CancellationToken.None);
        Assert.Equal(6500m, (await CashOn(db, cash, day)).MarketValue);
        Assert.Equal(cash.Id, (await new ListGoldPurchasesHandler(db).Handle(gold.Id, CancellationToken.None)).Single().CashAssetId);

        await update.Handle(dto.Id, new GoldPurchaseRequest(gold.Id, day, 2000, 66370, null, null, cash.Id), CancellationToken.None);
        Assert.Equal(8000m, (await CashOn(db, cash, day)).MarketValue);
        Assert.Single(await db.Transactions.Where(t => t.Type == TransactionType.Withdraw).ToListAsync());

        var latest = (await new ListGoldPurchasesHandler(db).Handle(gold.Id, CancellationToken.None)).Single();
        await new DeleteGoldPurchaseHandler(db, del).Handle(latest.Id, CancellationToken.None);
        Assert.Equal(10000m, (await CashOn(db, cash, day)).MarketValue);
    }

    [Fact]
    public async Task Editing_a_gold_purchase_with_an_invalid_cash_account_changes_nothing()
    {
        var (db, s, cash, save) = await Setup();
        var gold = new Asset { Id = Guid.NewGuid(), PortfolioId = cash.PortfolioId, UserId = UserId, Name = "Gold", Category = AssetCategory.GoldSaving, Unit = AssetUnit.Gram };
        db.Assets.Add(gold); await db.SaveChangesAsync();
        var add = new AddGoldPurchaseHandler(db, new Me(UserId), save);
        var update = new UpdateGoldPurchaseHandler(db, add, new DeleteTransactionHandler(db));
        var day = new DateOnly(2026, 2, 1);
        var dto = await add.Handle(new GoldPurchaseRequest(gold.Id, day, 3500, 66370, null, null, cash.Id), CancellationToken.None);

        // s is a stock, not a cash account -> must be refused before the old lot is deleted
        await Assert.ThrowsAsync<ValidationException>(() =>
            update.Handle(dto.Id, new GoldPurchaseRequest(gold.Id, day, 2000, 66370, null, null, s.Id), CancellationToken.None));

        var kept = (await new ListGoldPurchasesHandler(db).Handle(gold.Id, CancellationToken.None)).Single();
        Assert.Equal(3500m, kept.AmountPaid);
        Assert.Equal(cash.Id, kept.CashAssetId);
        Assert.Equal(6500m, (await CashOn(db, cash, day)).MarketValue);
    }

    [Fact]
    public async Task A_sell_with_no_net_proceeds_is_refused()
    {
        var (db, s, cash, save) = await Setup();
        await Save(save, new DateOnly(2026, 2, 1), Trade(s, "Buy", 10, 100, null));
        var res = await Save(save, new DateOnly(2026, 3, 1), Trade(s, "Sell", 1, 10, cash.Id, fee: 50));
        Assert.Equal(1, res.Failed);
    }
}
