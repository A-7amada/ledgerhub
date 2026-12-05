using LedgerHub.Domain.Common;

namespace LedgerHub.Domain.Finance;

/// <summary>LH-103: an employee expense claim, with the lines and receipts the employee submitted.</summary>
public class ExpenseClaim : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Code { get; set; } = "";
    public Guid EmployeeId { get; set; }
    public DateOnly ClaimDate { get; set; }
    public string? Notes { get; set; }
    /// <summary>Draft, Submitted, Approved or Rejected.</summary>
    public string Status { get; set; } = "Draft";
    public decimal Total { get; set; }
    public DateTime? SubmittedUtc { get; set; }
    public Guid? SubmittedByUserId { get; set; }
    public Guid? DecidedByUserId { get; set; }
    public DateTime? DecidedUtc { get; set; }
    public string? RejectionReason { get; set; }
    public Guid? JournalId { get; set; }
}

public class ExpenseClaimLine : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid ExpenseClaimId { get; set; }
    public string Description { get; set; } = "";
    public string AccountCode { get; set; } = "";
    public decimal Amount { get; set; }
    public string? ReceiptName { get; set; }
    public string? ReceiptContentType { get; set; }
    /// <summary>The receipt itself, kept with the claim so it survives a redeploy of a free-tier instance.</summary>
    public byte[]? ReceiptBytes { get; set; }
}
