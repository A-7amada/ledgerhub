using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LedgerHub.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection s, string connectionString)
    {
        s.AddScoped<TenantConnectionInterceptor>();
        s.AddScoped<AuditSaveChangesInterceptor>();
        s.AddSingleton(new TenantDbFactory(connectionString));
        s.AddSingleton<Services.AuthOptions>();
        return s.AddDbContext<AppDbContext>((sp, o) => o
            .UseNpgsql(connectionString).UseSnakeCaseNamingConvention()
            .AddInterceptors(sp.GetRequiredService<TenantConnectionInterceptor>(), sp.GetRequiredService<AuditSaveChangesInterceptor>()));
    }
}
