using LedgerHub.Domain.Common;

namespace LedgerHub.Domain.Ledger;

/// <summary>LH-061: a purchase request goes through the approval chain before it becomes an order.</summary>
public class PurchaseRequest : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Number { get; set; } = "";
    public DateOnly Date { get; set; }
    public string Status { get; set; } = "Draft"; // Draft, PendingApproval, Approved, Ordered
    public decimal Total { get; set; }
    public Guid? ApprovalRequestId { get; set; }
    public Guid? OrderId { get; set; }
}

public class PurchaseRequestLine : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid RequestId { get; set; }
    public Guid? ItemId { get; set; }
    public Guid? WarehouseId { get; set; }
    public string Description { get; set; } = "";
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal TaxRate { get; set; }
}

/// <summary>LH-061: purchase order. Draft, Confirmed, PartiallyReceived, Received, Closed.</summary>
public class PurchaseOrder : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Number { get; set; } = "";
    public Guid SupplierId { get; set; }
    public Guid? RequestId { get; set; }
    public DateOnly Date { get; set; }
    public string Status { get; set; } = "Draft";
    public decimal Net { get; set; }
    public decimal Tax { get; set; }
    public decimal Total { get; set; }
}

public class PurchaseOrderLine : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid OrderId { get; set; }
    public Guid? ItemId { get; set; }
    public Guid? WarehouseId { get; set; }
    public string Description { get; set; } = "";
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal TaxRate { get; set; }
    public decimal ReceivedQty { get; set; }
    public decimal BilledQty { get; set; }
}

/// <summary>LH-061: goods arriving against an order. Receipt is what puts stock on the shelf.</summary>
public class GoodsReceipt : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Number { get; set; } = "";
    public Guid OrderId { get; set; }
    public DateOnly Date { get; set; }
}

public class GoodsReceiptLine : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid ReceiptId { get; set; }
    public Guid OrderLineId { get; set; }
    public decimal Quantity { get; set; }
}
