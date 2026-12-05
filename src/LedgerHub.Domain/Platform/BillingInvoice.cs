using LedgerHub.Domain.Common;

namespace LedgerHub.Domain.Platform;

/// <summary>LH-082: one attempt to pay for a plan. The provider reference ties it to the callback that settles it.</summary>
public class BillingInvoice : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Reference { get; set; } = "";
    public Guid? PlanId { get; set; }
    public string PlanCode { get; set; } = "";
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "EGP";
    /// <summary>Pending, Paid or Failed.</summary>
    public string Status { get; set; } = "Pending";
    public string Provider { get; set; } = "manual";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime? SettledUtc { get; set; }
    public string? FailureReason { get; set; }
}

/// <summary>
/// LH-082: every provider callback is stored once by its event id, so a repeated webhook settles nothing twice.
/// </summary>
public class PaymentEvent : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Provider { get; set; } = "manual";
    public string EventId { get; set; } = "";
    /// <summary>payment.succeeded or payment.failed.</summary>
    public string Kind { get; set; } = "";
    public string Reference { get; set; } = "";
    public string Payload { get; set; } = "{}";
    public DateTime ReceivedUtc { get; set; } = DateTime.UtcNow;
}
