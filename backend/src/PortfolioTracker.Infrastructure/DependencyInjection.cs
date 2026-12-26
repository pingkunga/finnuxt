using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PortfolioTracker.Application.Common.Interfaces;
using PortfolioTracker.Application.Features.Risk;
using PortfolioTracker.Infrastructure.Persistence;
using PortfolioTracker.Infrastructure.Services;

namespace PortfolioTracker.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection s, IConfiguration config)
    {
        s.AddHttpContextAccessor();
        s.AddScoped<ICurrentUserService, CurrentUserService>();
        s.AddSingleton<IPasswordHasher, PasswordHasher>();
        s.AddSingleton<IJwtService, JwtService>();
        s.AddDbContext<AppDbContext>(o => o
            .UseNpgsql(config.GetConnectionString("Default"))
            .UseSnakeCaseNamingConvention());
        s.AddHttpClient<IPriceHistoryFetcher, YahooPriceFetcher>(c =>
        {
            c.BaseAddress = new Uri("https://query1.finance.yahoo.com/");
            c.Timeout = TimeSpan.FromSeconds(30);
            c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) PortfolioTracker/1.0");
        });
        // Python (numpy/scipy) sidecar for the risk page's third engine; Quant:PythonUrl unset => engine reports "unavailable".
        s.AddHttpClient<IRiskEngine, PythonRiskEngine>(c =>
        {
            var url = config["Quant:PythonUrl"];
            if (!string.IsNullOrWhiteSpace(url)) c.BaseAddress = new Uri(url.TrimEnd('/') + "/");
            c.Timeout = TimeSpan.FromSeconds(10);
        });
        s.AddScoped<IApplicationDbContext>(sp => sp.GetRequiredService<AppDbContext>());
        return s;
    }
}
