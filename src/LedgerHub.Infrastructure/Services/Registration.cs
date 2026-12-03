using LedgerHub.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace LedgerHub.Infrastructure.Services;

public static class ServiceRegistration
{
    public static IServiceCollection AddLedgerHubServices(this IServiceCollection s) => s
        .AddSingleton(sp => new AuthService(sp.GetRequiredService<TenantDbFactory>(), sp.GetRequiredService<AuthOptions>()))
        .AddSingleton(sp => new PermissionService(sp.GetRequiredService<TenantDbFactory>()))
        .AddSingleton(sp => new PlatformService(sp.GetRequiredService<TenantDbFactory>()))
        .AddSingleton(_ => FieldCrypto.FromEnvironment())
        .AddSingleton(sp => new IntegrationService(sp.GetRequiredService<TenantDbFactory>(), sp.GetRequiredService<FieldCrypto>()));
}
