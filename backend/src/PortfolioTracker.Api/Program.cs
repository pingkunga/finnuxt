using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using PortfolioTracker.Api;
using PortfolioTracker.Api.Endpoints;
using PortfolioTracker.Application;
using PortfolioTracker.Application.Features.Auth;
using PortfolioTracker.Application.Features.Risk;
using PortfolioTracker.Infrastructure;
using PortfolioTracker.QuantRef;
using PortfolioTracker.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton(builder.Configuration.GetSection("Auth").Get<RegistrationOptions>() ?? new RegistrationOptions());
builder.Services.AddSingleton(builder.Configuration.GetSection("Risk").Get<RiskOptions>() ?? new RiskOptions());
builder.Services.AddSingleton(builder.Configuration.GetSection("Research").Get<PortfolioTracker.Application.Features.Research.ResearchOptions>() ?? new PortfolioTracker.Application.Features.Research.ResearchOptions());
builder.Services.AddApplication();
builder.Services.AddScoped<PortfolioTracker.Application.Features.Risk.IRiskEngine, MathNetRiskEngine>();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidAudience = builder.Configuration["Jwt:Audience"],
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(builder.Configuration["Jwt:Key"]!)),
            ClockSkew = TimeSpan.FromSeconds(30)
        };
    });
builder.Services.AddAuthorization();

builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [])
    .AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();

app.UseExceptionHandler();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/healthz", () => Results.Ok()); // container healthcheck only

// One endpoint file per feature slice.
app.MapAuthEndpoints();
app.MapPortfolioEndpoints();
app.MapAssetEndpoints();
app.MapUpdateEntryEndpoints();
app.MapPriceHistoryEndpoints();
app.MapGoldEndpoints();
app.MapTransactionEndpoints();
app.MapDashboardEndpoints();
app.MapImportEndpoints();
app.MapRiskEndpoints();
app.MapResearchEndpoints();

if (builder.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();
}

app.Run();

public partial class Program;
