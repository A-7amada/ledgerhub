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
    /// <summary>LH-098: set when the goods were issued to a project, so the cost lands on its margin.</summary>
    public Guid? ProjectId { get; set; }
}

/// <summary>LH-066 transfer between warehouses. InTransit until received; the cost travels with the goods.</summary>
public class StockTransfer : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid ItemId { get; set; }
    public Guid FromWarehouseId { get; set; }
    public Guid ToWarehouseId { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public DateOnly ShippedDate { get; set; }
    public DateOnly? ReceivedDate { get; set; }
    public string Status { get; set; } = "InTransit"; // InTransit, Received
}

/// <summary>LH-064 stocktake: a count sheet for one warehouse. Variances post only after a second user approves.</summary>
public class Stocktake : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid WarehouseId { get; set; }
    public DateOnly Date { get; set; }
    public string Status { get; set; } = "Open"; // Open, Approved
    public Guid? CreatedBy { get; set; }
    public Guid? ApprovedBy { get; set; }
}

public class StocktakeLine : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid StocktakeId { get; set; }
    public Guid ItemId { get; set; }
    public decimal SystemQty { get; set; }
    public decimal? CountedQty { get; set; }
}

/// <summary>LH-065 batch with an expiry date (optional per item). Quantity is what is left of the batch in that warehouse.</summary>
public class StockBatch : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid ItemId { get; set; }
    public Guid WarehouseId { get; set; }
    public string BatchNo { get; set; } = "";
    public DateOnly Expiry { get; set; }
    public decimal Quantity { get; set; }
}
