using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LedgerHub.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection s, string connectionString)
        => s.AddDbContext<AppDbContext>(o => o.UseNpgsql(connectionString));
}
