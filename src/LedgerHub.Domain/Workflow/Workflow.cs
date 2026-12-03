using LedgerHub.Domain.Common;

namespace LedgerHub.Domain.Workflow;

public class ApprovalChain : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string DocType { get; set; } = "";
    public decimal MinAmount { get; set; }
    public decimal? MaxAmount { get; set; } // null = no upper bound
}

/// <summary>Steps with the same Order run in parallel: all of them must approve.</summary>
public class ApprovalStep : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid ChainId { get; set; }
    public int Order { get; set; }
    public Guid? RoleId { get; set; }
    public Guid? UserId { get; set; }
}

public static class ApprovalStatus
{
    public const string Pending = "Pending", Approved = "Approved", Rejected = "Rejected";
}

public class ApprovalRequest : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string DocType { get; set; } = "";
    public Guid DocId { get; set; }
    public decimal Amount { get; set; }
    public Guid RequesterId { get; set; }
    public Guid ChainId { get; set; }
    public string Status { get; set; } = ApprovalStatus.Pending;
    public int CurrentOrder { get; set; }
    public string? RejectReason { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime? ReminderSentUtc { get; set; }
    public DateTime? EscalatedUtc { get; set; }
    public Guid? EscalatedToRoleId { get; set; }
}

public class ApprovalAction : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid RequestId { get; set; }
    public Guid StepId { get; set; }
    public Guid UserId { get; set; }
    public Guid? OnBehalfOfUserId { get; set; }
    public string Decision { get; set; } = ""; // Approve or Reject
    public string? Reason { get; set; }
    public DateTime AtUtc { get; set; }
}

public class Delegation : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid FromUserId { get; set; }
    public Guid ToUserId { get; set; }
    public DateTime FromUtc { get; set; }
    public DateTime ToUtc { get; set; }
}

public class SodRule : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string ActionA { get; set; } = "";
    public string ActionB { get; set; } = "";
    public bool Enabled { get; set; } = true;
}

public class DocumentAction : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string DocType { get; set; } = "";
    public Guid DocId { get; set; }
    public Guid UserId { get; set; }
    public string Action { get; set; } = "";
}

public static class JobStatus
{
    public const string Pending = "Pending", Done = "Done", DeadLetter = "DeadLetter";
}

public class Job : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Type { get; set; } = "";
    public string Payload { get; set; } = "{}";
    public string Status { get; set; } = JobStatus.Pending;
    public int Attempts { get; set; }
    public int MaxAttempts { get; set; } = 5;
    public DateTime RunAfterUtc { get; set; }
    public string? LastError { get; set; }
    public string CorrelationId { get; set; } = Guid.NewGuid().ToString("N");
    public DateTime CreatedUtc { get; set; }
}
