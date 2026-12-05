using System.Reflection;
using LedgerHub.Application;
using LedgerHub.Domain.Common;
using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-001 T2: dependency rule. LH-003 T2: tenant entities have TenantId.
public class ArchitectureTests
{
    private static readonly Assembly Domain = typeof(ITenantOwned).Assembly;
    private static readonly Assembly App = typeof(ITenantContext).Assembly;
    private static readonly Assembly Infra = typeof(AppDbContext).Assembly;
    private static readonly Assembly Web = typeof(Program).Assembly;

    private static IEnumerable<string> Refs(Assembly a) =>
        a.GetReferencedAssemblies().Select(r => r.Name!).Where(n => n.StartsWith("LedgerHub."));

    [Fact] public void Domain_references_no_other_layer() => Assert.Empty(Refs(Domain));

    [Fact]
    public void Application_references_only_Domain() =>
        Assert.DoesNotContain(Refs(App), n => n is "LedgerHub.Infrastructure" or "LedgerHub.Web");

    [Fact]
    public void Infrastructure_does_not_reference_Web() =>
        Assert.DoesNotContain("LedgerHub.Web", Refs(Infra));

    [Fact]
    public void Every_entity_except_Tenant_is_tenant_owned()
    {
        using var db = new AppDbContext(new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=none").Options);
        var offenders = db.Model.GetEntityTypes()
            .Select(e => e.ClrType)
            .Where(t => t.Name is not ("Tenant" or "Plan" or "PlatformSetting" or "IntegrationLink" or "PairingCode") && !typeof(ITenantOwned).IsAssignableFrom(t))
            .Select(t => t.Name).ToList();
        Assert.Empty(offenders);
    }
}

public class ConnectionStringTests
{
    [Fact]
    public void Neon_style_url_is_converted_with_ssl()
    {
        var cs = LedgerHub.Infrastructure.ConnectionStrings.Normalize("postgres://user:p%40ss@host.example:5432/db1?sslmode=require");
        Assert.Contains("Host=host.example", cs);
        Assert.Contains("Password=p@ss", cs);
        Assert.Contains("SSL Mode=Require", cs);
    }
}
