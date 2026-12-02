namespace LedgerHub.Application;

/// <summary>Current tenant (and user) for a request or job. Null tenant means no context (RLS returns no rows).</summary>
public interface ITenantContext
{
    Guid? TenantId { get; }
    Guid? UserId { get; }
}

public sealed class FixedTenantContext : ITenantContext
{
    public FixedTenantContext(Guid? tenantId, Guid? userId = null) { TenantId = tenantId; UserId = userId; }
    public Guid? TenantId { get; }
    public Guid? UserId { get; }
}
