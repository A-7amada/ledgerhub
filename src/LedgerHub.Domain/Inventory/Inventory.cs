using LedgerHub.Domain.Common;

namespace LedgerHub.Domain.Inventory;

public class Warehouse : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
}

/// <summary>Current quantity and weighted average cost per item and warehouse.</summary>
public class StockBalance : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid ItemId { get; set; }
    public Guid WarehouseId { get; set; }
    public decimal Quantity { get; set; }
    public decimal AvgCost { get; set; }
}

/// <summary>Immutable stock movement. Quantity is signed. UnitCost is the cost used (purchase cost for receipts, WAC for issues).</summary>
public class StockMove : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid ItemId { get; set; }
    public Guid WarehouseId { get; set; }
    public DateOnly Date { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public string Kind { get; set; } = "";
    public string? Reference { get; set; }
    public Guid? JournalId { get; set; }
}
