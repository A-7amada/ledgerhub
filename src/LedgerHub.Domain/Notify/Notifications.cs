using LedgerHub.Domain.Common;

namespace LedgerHub.Domain.Notify;

/// <summary>LH-071: one in-app notification for one user, rendered in both languages so the UI can switch.</summary>
public class Notification : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    public string TemplateCode { get; set; } = "";
    public string TitleEn { get; set; } = "";
    public string TitleAr { get; set; } = "";
    public string BodyEn { get; set; } = "";
    public string BodyAr { get; set; } = "";
    public string? LinkUrl { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime? ReadUtc { get; set; }
}

/// <summary>LH-071: how one user wants to be told. In-app is always on; email and WhatsApp follow this row.</summary>
public class NotificationPreference : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    public bool EmailEnabled { get; set; } = true;
    public bool WhatsAppEnabled { get; set; }
    public string? WhatsAppNumber { get; set; }
    /// <summary>en or ar: the language the email and WhatsApp messages use.</summary>
    public string Language { get; set; } = "en";
}

/// <summary>LH-071: one row per channel attempt for a notification, so a preference is visible on screen.</summary>
public class NotificationDelivery : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid NotificationId { get; set; }
    public Guid UserId { get; set; }
    /// <summary>inapp, email or whatsapp.</summary>
    public string Channel { get; set; } = "";
    /// <summary>Sent, Pending (channel chosen, no provider configured yet) or Skipped (preference off or no number).</summary>
    public string Status { get; set; } = "";
    public string? Detail { get; set; }
    public DateTime CreatedUtc { get; set; }
}
