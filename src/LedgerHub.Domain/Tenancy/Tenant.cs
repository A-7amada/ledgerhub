namespace LedgerHub.Domain.Tenancy;

public class Tenant
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string ShortName { get; set; } = "";
    public TenantStatus Status { get; set; } = TenantStatus.Active;
    public string? SuspensionReason { get; set; }
    public Guid? PlanId { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

public enum TenantStatus { Active = 0, Suspended = 1, Archived = 2 }
