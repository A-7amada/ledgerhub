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
    /// <summary>LH-081: when the trial ends. Null on a company that never had one.</summary>
    public DateTime? TrialEndsUtc { get; set; }
    /// <summary>LH-081: when the subscription fell past due; the grace days run from here.</summary>
    public DateTime? PastDueSinceUtc { get; set; }
    /// <summary>LH-081: when the company was archived; the retention setting runs from here.</summary>
    public DateTime? ArchivedUtc { get; set; }
}

public enum TenantStatus { Active = 0, Suspended = 1, Archived = 2, Trial = 3, PastDue = 4 }
