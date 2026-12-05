using LedgerHub.Domain.Common;

namespace LedgerHub.Domain.Platform;

/// <summary>
/// LH-084: one committed import file. The batch keeps the ids it created, so the whole import can be undone
/// inside the rollback window. A preview writes no batch and no rows.
/// </summary>
public class ImportBatch : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    /// <summary>customers, suppliers, items, employees or opening_balances.</summary>
    public string Kind { get; set; } = "";
    /// <summary>Committed or RolledBack.</summary>
    public string Status { get; set; } = "Committed";
    public int RowsCreated { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime? RolledBackUtc { get; set; }
    /// <summary>Undo closes at this time; the window is the platform setting import.rollback_hours.</summary>
    public DateTime RollbackUntilUtc { get; set; }
    /// <summary>The created row ids (and, for opening balances, the journal), as JSON.</summary>
    public string Payload { get; set; } = "{}";
    public Guid? UserId { get; set; }
}
