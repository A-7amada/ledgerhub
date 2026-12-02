using LedgerHub.Domain.Common;

namespace LedgerHub.Domain.Audit;

public class AuditEntry : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid? UserId { get; set; }
    public string Action { get; set; } = "";      // create, update, delete, permission.denied, tenant.suspend ...
    public string Entity { get; set; } = "";
    public string? EntityId { get; set; }
    public string? Before { get; set; }           // JSON
    public string? After { get; set; }            // JSON
    public DateTime AtUtc { get; set; } = DateTime.UtcNow;
}
