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
