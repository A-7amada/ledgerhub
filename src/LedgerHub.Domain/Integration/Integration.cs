using LedgerHub.Domain.Common;

namespace LedgerHub.Domain.Integration;

/// <summary>Not tenant-row-level: looked up by public key id before the tenant is known. Holds only hashes and encrypted secrets.</summary>
public class IntegrationLink
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid LinkedTenantId { get; set; }
    public string ExternalCompanyId { get; set; } = "";
    public string KeyId { get; set; } = "";
    public string ApiKeyHash { get; set; } = "";
    public string SigningSecretEnc { get; set; } = "";
    public bool Active { get; set; } = true;
    public DateTime LinkedUtc { get; set; }
    public DateTime? LastEventUtc { get; set; }
}

public class PairingCode
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid LinkedTenantId { get; set; }
    public string CodeHash { get; set; } = "";
    public DateTime ExpiresUtc { get; set; }
    public bool Used { get; set; }
}

public class WebhookEvent : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string EventId { get; set; } = "";
    public string Type { get; set; } = "";
    public string Payload { get; set; } = "";
    public DateTime ReceivedUtc { get; set; }
}

public class OutboxEvent : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Type { get; set; } = "";
    public string Payload { get; set; } = "";
    public string Signature { get; set; } = "";
    public DateTime CreatedUtc { get; set; }
}

/// <summary>LH-137: one row per PeopleHub payroll run and calculation version that was posted here. Keeps the posting idempotent and links the run to its journal.</summary>
public class PayrollPosting : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string RunId { get; set; } = "";
    public int CalcVersion { get; set; }
    public string Period { get; set; } = "";
    public Guid JournalId { get; set; }
    public decimal NetPayable { get; set; }
    public decimal TotalDebit { get; set; }
    public bool Superseded { get; set; }
    /// <summary>LH-139: the PeopleHub event this ack answers, and what PeopleHub declared as its debit total before our rounding.</summary>
    public string EventId { get; set; } = "";
    public decimal PeopleHubTotal { get; set; }
    public DateTime PostedUtc { get; set; }
}
