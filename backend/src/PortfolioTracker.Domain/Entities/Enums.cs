namespace PortfolioTracker.Domain.Entities;

public enum PortfolioType { Broker, Bank, AssetMgmt, CryptoExchange, P2P, GoldShop, Other }

public enum AssetCategory
{
    StockPort, MutualFund, RMF, LTF_SSF, FixedIncome, Deposit,
    Crypto, GoldSaving, Lottery, CashOnHand, P2PLending, PortCash
}

public enum AssetUnit { THB, Share, Gram, Coin }

public enum TransactionType { Buy, Sell, Deposit, Withdraw, Dividend, Interest, Fee, Adjust }
