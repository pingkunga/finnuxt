using PortfolioTracker.Application.Features.Assets;
using PortfolioTracker.Application.Features.Auth;
using PortfolioTracker.Application.Features.Dashboard;
using PortfolioTracker.Application.Features.Gold;
using PortfolioTracker.Application.Features.Import;
using PortfolioTracker.Application.Features.MarketPrices;
using PortfolioTracker.Application.Features.Portfolios;
using PortfolioTracker.Application.Features.Risk;
using PortfolioTracker.Application.Features.Transactions;
using PortfolioTracker.Application.Features.Lots;
using PortfolioTracker.Application.Features.UpdateEntry;

namespace PortfolioTracker.Api.Endpoints;

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/auth");
        g.MapGet("/registration", (RegistrationOptions o) => new RegistrationInfo(o.Open, o.InviteRequired));
        g.MapPost("/register", (RegisterRequest r, RegisterHandler h, CancellationToken ct) => h.Handle(r, ct));
        g.MapPost("/login", (LoginRequest r, LoginHandler h, CancellationToken ct) => h.Handle(r, ct));
        g.MapPost("/refresh", (RefreshRequest r, RefreshHandler h, CancellationToken ct) => h.Handle(r, ct));
        g.MapGet("/me", (GetMeHandler h, CancellationToken ct) => h.Handle(ct)).RequireAuthorization();
    }
}

public static class PortfolioEndpoints
{
    public static void MapPortfolioEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/portfolios").RequireAuthorization();
        g.MapGet("", (ListPortfoliosHandler h, CancellationToken ct) => h.Handle(ct));
        g.MapPost("", async (PortfolioRequest r, CreatePortfolioHandler h, CancellationToken ct) =>
            Results.Created("/api/portfolios", await h.Handle(r, ct)));
        g.MapPut("/{id:guid}", (Guid id, PortfolioRequest r, UpdatePortfolioHandler h, CancellationToken ct) => h.Handle(id, r, ct));
        g.MapDelete("/{id:guid}", async (Guid id, DeletePortfolioHandler h, CancellationToken ct) =>
        { await h.Handle(id, ct); return Results.NoContent(); });
    }
}

public static class AssetEndpoints
{
    public static void MapAssetEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/assets").RequireAuthorization();
        g.MapGet("", (Guid? portfolioId, ListAssetsHandler h, CancellationToken ct) => h.Handle(portfolioId, ct));
        g.MapPost("", async (AssetRequest r, CreateAssetHandler h, CancellationToken ct) =>
            Results.Created("/api/assets", await h.Handle(r, ct)));
        g.MapPut("/{id:guid}", (Guid id, AssetRequest r, UpdateAssetHandler h, CancellationToken ct) => h.Handle(id, r, ct));
        g.MapDelete("/{id:guid}", async (Guid id, DeleteAssetHandler h, CancellationToken ct) =>
        { await h.Handle(id, ct); return Results.NoContent(); });
        g.MapGet("/{id:guid}/history", (Guid id, GetAssetHistoryHandler h, CancellationToken ct) => h.Handle(id, ct));
        g.MapGet("/{id:guid}/lots", (Guid id, GetLotsHandler h, CancellationToken ct) => h.Handle(id, ct));
    }
}

public static class PriceHistoryEndpoints
{
    public static void MapPriceHistoryEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/price-history").RequireAuthorization();
        g.MapPost("/sync", (SyncPricesRequest r, SyncPricesHandler h, CancellationToken ct) => h.Handle(r, ct));
        g.MapGet("/suggest", (DateOnly date, SuggestPricesHandler h, CancellationToken ct) => h.Handle(date, ct));
    }
}

public static class UpdateEntryEndpoints
{
    public static void MapUpdateEntryEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/update-entry").RequireAuthorization();
        g.MapGet("", (bool? includeInactive, GetGridHandler h, CancellationToken ct) => h.Handle(includeInactive ?? false, ct));
        g.MapPost("", (SaveEntriesRequest r, SaveEntriesHandler h, CancellationToken ct) => h.Handle(r, ct));
    }
}

public static class GoldEndpoints
{
    public static void MapGoldEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/gold").RequireAuthorization();
        g.MapGet("/purchases", (Guid? assetId, ListGoldPurchasesHandler h, CancellationToken ct) => h.Handle(assetId, ct));
        g.MapPost("/purchases", async (GoldPurchaseRequest r, AddGoldPurchaseHandler h, CancellationToken ct) =>
            Results.Created("/api/gold/purchases", await h.Handle(r, ct)));
        g.MapPut("/purchases/{id:guid}", (Guid id, GoldPurchaseRequest r, UpdateGoldPurchaseHandler h, CancellationToken ct) => h.Handle(id, r, ct));
        g.MapDelete("/purchases/{id:guid}", (Guid id, DeleteGoldPurchaseHandler h, CancellationToken ct) => h.Handle(id, ct));
        g.MapGet("/summary", (Guid? assetId, GetGoldSummaryHandler h, CancellationToken ct) => h.Handle(assetId, ct));
    }
}

public static class TransactionEndpoints
{
    public static void MapTransactionEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/transactions").RequireAuthorization();
        g.MapDelete("/{id:guid}", (Guid id, DeleteTransactionHandler h, CancellationToken ct) => h.Handle(id, ct));
    }
}

public static class DashboardEndpoints
{
    public static void MapDashboardEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/dashboard").RequireAuthorization();
        g.MapGet("/summary", (GetSummaryHandler h, CancellationToken ct) => h.Handle(ct));
        g.MapGet("/allocation", (GetAllocationHandler h, CancellationToken ct) => h.Handle(ct));
        g.MapGet("/by-portfolio", (GetByPortfolioHandler h, CancellationToken ct) => h.Handle(ct));
        g.MapGet("/history", (GetHistoryHandler h, CancellationToken ct) => h.Handle(ct));
        g.MapGet("/top-movers", (GetTopMoversHandler h, CancellationToken ct) => h.Handle(ct));
    }
}

public static class ImportEndpoints
{
    public static void MapImportEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/import").RequireAuthorization();
        g.MapPost("/preview", (ImportRequest r, PreviewImportHandler h, CancellationToken ct) => h.Handle(r, ct));
        g.MapPost("/commit", (ImportRequest r, CommitImportHandler h, CancellationToken ct) => h.Handle(r, ct));
    }
}

public static class ResearchEndpoints
{
    // Read-only and exploratory. The client can narrow the dates and switch the kill-rule overlay on; it cannot send symbols,
    // lag, costs, caps or limits (all fixed server-side in ResearchOptions).
    public static void MapResearchEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/research").RequireAuthorization();
        g.MapGet("/walkforward", (DateOnly? from, DateOnly? to, DateOnly? maxDate, bool? overlay, PortfolioTracker.Application.Features.Research.GetWalkForwardHandler h, CancellationToken ct) =>
            h.Handle(new PortfolioTracker.Application.Features.Research.WalkForwardQuery(from, to, maxDate, overlay ?? false), ct));
    }
}

public static class RiskEndpoints
{
    public static void MapRiskEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/risk").RequireAuthorization();
        g.MapGet("", (DateOnly? from, DateOnly? to, DateOnly? weightsAsOf, string? engine, string? tickers, DateOnly? maxDate, GetRiskHandler h, CancellationToken ct) =>
            h.Handle(new RiskQuery(from, to, weightsAsOf, engine, tickers?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), maxDate), ct));
    }
}
