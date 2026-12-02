using LedgerHub.Application;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Persistence;

/// <summary>Builds contexts bound to an explicit tenant. Used by login, platform admin and background jobs.</summary>
public class TenantDbFactory
{
    private readonly string _cs;
    public TenantDbFactory(string connectionString) => _cs = connectionString;

    /// <param name="asAppRole">true: run as non-owner ledgerhub_app (RLS enforced, audit append-only). false: owner (migrations, platform admin).</param>
    public AppDbContext Create(Guid? tenantId, Guid? userId = null, bool asAppRole = true)
    {
        var opts = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(_cs).UseSnakeCaseNamingConvention()
            .AddInterceptors(new TenantConnectionInterceptor(new FixedTenantContext(tenantId, userId), asAppRole),
                             new AuditSaveChangesInterceptor(new FixedTenantContext(tenantId, userId)))
            .Options;
        return new AppDbContext(opts);
    }
}
