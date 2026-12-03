using LedgerHub.Domain.Common;

namespace LedgerHub.Domain.Tenancy;

/// <summary>First tenant-owned entity. Used by the workforce-to-ledger wedge.</summary>
public class CostCentre : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Code { get; set; } = "";
    public string NameAr { get; set; } = "";
    public string NameEn { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public Guid? ParentId { get; set; }
    /// <summary>Set once a posted document references it. Used cost centres can only be deactivated.</summary>
    public bool IsUsed { get; set; }
}
