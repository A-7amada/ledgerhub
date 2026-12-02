namespace LedgerHub.Domain.Common;

/// <summary>Marker for entities that belong to one tenant. Every such table gets RLS (Sprint 1).</summary>
public interface ITenantOwned
{
    Guid TenantId { get; set; }
}
