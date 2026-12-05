using LedgerHub.Domain.Common;

namespace LedgerHub.Domain.Channels;

/// <summary>LH-072: a WhatsApp number linked to one user, verified by a one-time code.</summary>
public class WhatsAppLink : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    /// <summary>Digits only, international form without a plus, e.g. 201234567890.</summary>
    public string Number { get; set; } = "";
    public string? CodeHash { get; set; }
    public DateTime? CodeExpiresUtc { get; set; }
    public DateTime? VerifiedUtc { get; set; }
    public DateTime CreatedUtc { get; set; }
}

/// <summary>LH-072: every inbound and outbound bot message, so a conversation can be read back.</summary>
public class WhatsAppMessage : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid? UserId { get; set; }
    public string Number { get; set; } = "";
    /// <summary>in or out.</summary>
    public string Direction { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTime AtUtc { get; set; }
}

/// <summary>LH-072: an approve or reject waiting for the user to confirm with YES, so one word cannot commit it.</summary>
public class WhatsAppPendingAction : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    /// <summary>approve or reject.</summary>
    public string Kind { get; set; } = "";
    public Guid RequestId { get; set; }
    public DateTime ExpiresUtc { get; set; }
    public DateTime? DoneUtc { get; set; }
}
