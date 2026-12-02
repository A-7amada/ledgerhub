namespace LedgerHub.Application;

/// <summary>Current tenant for a request or job. Null means no context (RLS returns no rows).</summary>
public interface ITenantContext
{
    Guid? TenantId { get; }
}
