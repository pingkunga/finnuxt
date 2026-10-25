using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PortfolioTracker.Application.Common.Interfaces;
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
        s.AddScoped<IApplicationDbContext>(sp => sp.GetRequiredService<AppDbContext>());
        return s;
    }
}
