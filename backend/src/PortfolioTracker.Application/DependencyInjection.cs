using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PortfolioTracker.Application.Features.MarketPrices;
using PortfolioTracker.Application.Features.Assets;
using PortfolioTracker.Application.Features.Auth;
using PortfolioTracker.Application.Features.Dashboard;
using PortfolioTracker.Application.Features.Gold;
using PortfolioTracker.Application.Features.Import;
using PortfolioTracker.Application.Features.Lots;
using PortfolioTracker.Application.Features.Portfolios;
using PortfolioTracker.Application.Features.Risk;
using PortfolioTracker.Application.Features.Transactions;
using PortfolioTracker.Application.Features.UpdateEntry;

namespace PortfolioTracker.Application;

public static class DependencyInjection
{
    // No mediator: each slice's handler is registered directly and injected into its endpoint.
    public static IServiceCollection AddApplication(this IServiceCollection s)
    {
        s.TryAddSingleton(TimeProvider.System);
        s.AddScoped<SyncPricesHandler>();
        s.AddScoped<SuggestPricesHandler>();
        s.AddScoped<TokenIssuer>();
        s.AddScoped<RegisterHandler>().AddScoped<LoginHandler>().AddScoped<RefreshHandler>().AddScoped<GetMeHandler>();
        s.AddScoped<ListPortfoliosHandler>().AddScoped<CreatePortfolioHandler>()
         .AddScoped<UpdatePortfolioHandler>().AddScoped<DeletePortfolioHandler>();
        s.AddScoped<ListAssetsHandler>().AddScoped<CreateAssetHandler>()
         .AddScoped<UpdateAssetHandler>().AddScoped<DeleteAssetHandler>();
        s.AddScoped<GetGridHandler>().AddScoped<SaveEntriesHandler>();
        s.AddScoped<GetLotsHandler>();
        s.AddScoped<AddGoldPurchaseHandler>().AddScoped<ListGoldPurchasesHandler>().AddScoped<DeleteGoldPurchaseHandler>().AddScoped<UpdateGoldPurchaseHandler>().AddScoped<GetGoldSummaryHandler>();
        s.AddScoped<GetAssetHistoryHandler>().AddScoped<DeleteTransactionHandler>();
        s.AddScoped<GetSummaryHandler>().AddScoped<GetAllocationHandler>()
         .AddScoped<GetHistoryHandler>().AddScoped<GetTopMoversHandler>().AddScoped<GetByPortfolioHandler>();
        s.AddScoped<GetRiskHandler>().AddScoped<IRiskEngine, PlainRiskEngine>();
        s.AddScoped<PortfolioTracker.Application.Features.Research.GetWalkForwardHandler>();
        s.AddScoped<PreviewImportHandler>().AddScoped<CommitImportHandler>();
        return s;
    }
}
