using LedgerHub.Domain.Common;

namespace LedgerHub.Domain.Ledger;

/// <summary>LH-060: a dated price list. A line is the price of an item while the list covers the document date.</summary>
public class PriceList : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Name { get; set; } = "";
    public DateOnly ValidFrom { get; set; }
    public DateOnly ValidTo { get; set; }
    public string CurrencyCode { get; set; } = "EGP";
}

public class PriceListLine : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid PriceListId { get; set; }
    public Guid ItemId { get; set; }
    public decimal UnitPrice { get; set; }
}

/// <summary>LH-060: quote to order. Draft, Sent, Accepted, Ordered, Expired.</summary>
public class Quote : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Number { get; set; } = "";
    public Guid CustomerId { get; set; }
    public DateOnly Date { get; set; }
    public DateOnly ValidUntil { get; set; }
    public string Status { get; set; } = "Draft";
    public decimal Net { get; set; }
    public decimal Tax { get; set; }
    public decimal Total { get; set; }
    public Guid? OrderId { get; set; }
}

public class QuoteLine : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid QuoteId { get; set; }
    public Guid? ItemId { get; set; }
    public string Description { get; set; } = "";
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal DiscountPct { get; set; }
    public decimal TaxRate { get; set; }
    public decimal Net { get; set; }
    public decimal Tax { get; set; }
}

/// <summary>LH-060: sales order. Draft, PendingApproval, Confirmed, PartiallyDelivered, Delivered, Invoiced, Cancelled.</summary>
public class SalesOrder : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Number { get; set; } = "";
    public Guid CustomerId { get; set; }
    public Guid? QuoteId { get; set; }
    public DateOnly Date { get; set; }
    public string Status { get; set; } = "Draft";
    /// <summary>Whole-order discount. Anything above the tenant limit goes to the approval chain.</summary>
    public decimal DiscountPct { get; set; }
    public decimal Net { get; set; }
    public decimal Tax { get; set; }
    public decimal Total { get; set; }
    public Guid? ApprovalRequestId { get; set; }
}

public class SalesOrderLine : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid OrderId { get; set; }
    public Guid? ItemId { get; set; }
    public Guid? WarehouseId { get; set; }
    public string Description { get; set; } = "";
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal DiscountPct { get; set; }
    public decimal TaxRate { get; set; }
    public decimal Net { get; set; }
    public decimal Tax { get; set; }
    public decimal DeliveredQty { get; set; }
    public decimal InvoicedQty { get; set; }
}

/// <summary>LH-060: goods leaving for a customer. Several deliveries may fill one order.</summary>
public class DeliveryNote : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Number { get; set; } = "";
    public Guid OrderId { get; set; }
    public DateOnly Date { get; set; }
}

public class DeliveryLine : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid DeliveryId { get; set; }
    public Guid OrderLineId { get; set; }
    public decimal Quantity { get; set; }
}
