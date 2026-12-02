using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LedgerHub.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection s, string connectionString)
    {
        s.AddScoped<TenantConnectionInterceptor>();
        return s.AddDbContext<AppDbContext>((sp, o) => o
            .UseNpgsql(connectionString).UseSnakeCaseNamingConvention()
            .AddInterceptors(sp.GetRequiredService<TenantConnectionInterceptor>()));
    }
}
