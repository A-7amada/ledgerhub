using LedgerHub.Application;

namespace LedgerHub.Web;

/// <summary>Placeholder until authentication supplies the tenant (Sprint 1, LH-010/LH-011).</summary>
public class NullTenantContext : ITenantContext
{
    public Guid? TenantId => null;
    public Guid? UserId => null;
}
