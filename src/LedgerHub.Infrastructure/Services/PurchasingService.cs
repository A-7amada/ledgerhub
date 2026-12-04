using System.Globalization;
using LedgerHub.Domain.Ledger;
using LedgerHub.Infrastructure.Persistence;
using LedgerHub.Domain.Master;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Services;

public record PurchaseLine(Guid? ItemId, Guid? WarehouseId, string Description, decimal Quantity, decimal UnitPrice, decimal TaxRate);

/// <summary>
/// LH-061 purchase flow: request, order, receipt, bill. A request above nothing goes through the approval chain, the
/// receipt is what puts stock on the shelf and is capped by the tenant tolerance, and the bill is matched against what
/// was received and ordered before it is trusted.
/// </summary>
public class PurchasingService : TenantService
{
    private readonly ApprovalService _approvals;
    private readonly InventoryService _inv;
    private readonly PurchasesService _bills;

    public PurchasingService(TenantDbFactory f, Guid t, Guid? u = null) : base(f, t, u)
    {
        _approvals = new ApprovalService(f, t, u);
        _inv = new InventoryService(f, t, u);
        _bills = new PurchasesService(f, t, u);
    }

    public const string ReceiptToleranceKey = "purchasing.receipt.tolerance.pct";
    public const string MatchToleranceKey = "purchasing.match.tolerance";

    private async Task<decimal> SettingAsync(string key, decimal dflt)
    {
        await using var db = Db();
        var v = await db.TenantSettings.AsNoTracking().Where(s => s.Key == key).Select(s => s.Value).FirstOrDefaultAsync();
        return decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : dflt;
    }

    /// <summary>How much more than ordered may arrive, in percent. Zero unless set.</summary>
    public Task<decimal> ReceiptTolerancePctAsync() => SettingAsync(ReceiptToleranceKey, 0m);

    /// <summary>How far a bill may differ from the received value before it is flagged. One piastre unless set.</summary>
    public Task<decimal> MatchToleranceAsync() => SettingAsync(MatchToleranceKey, 0.01m);

    public async Task<PurchaseRequest> CreateRequestAsync(DateOnly date, IEnumerable<PurchaseLine> lines)
    {
        await using var db = Db();
        var r = new PurchaseRequest { TenantId = TenantId, Date = date };
        r.Number = "PRQ-" + ((await db.PurchaseRequests.CountAsync()) + 1).ToString("D5");
        foreach (var l in lines)
        {
            if (l.Quantity <= 0) throw new DomainRuleException("A request line needs a quantity greater than zero.");
            if (l.UnitPrice < 0) throw new DomainRuleException("A request line price cannot be negative.");
            db.PurchaseRequestLines.Add(new PurchaseRequestLine { TenantId = TenantId, RequestId = r.Id, ItemId = l.ItemId, WarehouseId = l.WarehouseId,
                Description = l.Description, Quantity = l.Quantity, UnitPrice = l.UnitPrice, TaxRate = l.TaxRate });
            r.Total += Money.Round(l.Quantity * l.UnitPrice * (1 + l.TaxRate));
        }
        if (r.Total <= 0) throw new DomainRuleException("A purchase request needs at least one line with a value.");
        db.PurchaseRequests.Add(r);
        await db.SaveChangesAsync();
        return r;
    }

    /// <summary>Submitting goes to the approval chain when one covers the amount; with no chain the request is approved at once.</summary>
    public async Task<PurchaseRequest> SubmitRequestAsync(Guid requestId, Guid requesterId)
    {
        await using var db = Db();
        var r = await db.PurchaseRequests.FirstAsync(x => x.Id == requestId);
        if (r.Status != "Draft") throw new DomainRuleException("Only a draft request can be submitted.");
        var req = await _approvals.SubmitAsync("purchase_request", r.Id, r.Total, requesterId);
        if (req == null) r.Status = "Approved";
        else { r.ApprovalRequestId = req.Id; r.Status = "PendingApproval"; }
        await db.SaveChangesAsync();
        return r;
    }

    public async Task<PurchaseRequest> PostApprovedRequestAsync(Guid requestId)
    {
        await using var db = Db();
        var r = await db.PurchaseRequests.FirstAsync(x => x.Id == requestId);
        var st = await db.ApprovalRequests.Where(x => x.Id == r.ApprovalRequestId).Select(x => x.Status).FirstOrDefaultAsync();
        if (r.Status != "PendingApproval" || st != Domain.Workflow.ApprovalStatus.Approved) throw new DomainRuleException("The request is not approved.");
        r.Status = "Approved";
        await db.SaveChangesAsync();
        return r;
    }

    /// <summary>An approved request becomes a purchase order for a supplier.</summary>
    public async Task<PurchaseOrder> OrderFromRequestAsync(Guid requestId, Guid supplierId)
    {
        await using var db = Db();
        var r = await db.PurchaseRequests.FirstAsync(x => x.Id == requestId);
        if (r.Status != "Approved") throw new DomainRuleException("Only an approved request becomes an order.");
        var rl = await db.PurchaseRequestLines.Where(x => x.RequestId == requestId).ToListAsync();
        var o = new PurchaseOrder { TenantId = TenantId, SupplierId = supplierId, RequestId = r.Id, Date = r.Date };
        o.Number = "PO-" + ((await db.PurchaseOrders.CountAsync()) + 1).ToString("D5");
        db.PurchaseOrders.Add(o);
        foreach (var l in rl)
        {
            var net = Money.Round(l.Quantity * l.UnitPrice);
            var tax = Money.Round(net * l.TaxRate);
            db.PurchaseOrderLines.Add(new PurchaseOrderLine { TenantId = TenantId, OrderId = o.Id, ItemId = l.ItemId, WarehouseId = l.WarehouseId,
                Description = l.Description, Quantity = l.Quantity, UnitPrice = l.UnitPrice, TaxRate = l.TaxRate });
            o.Net += net; o.Tax += tax;
        }
        o.Total = o.Net + o.Tax;
        r.Status = "Ordered"; r.OrderId = o.Id;
        await db.SaveChangesAsync();
        return o;
    }

    public async Task<PurchaseOrder> ConfirmOrderAsync(Guid orderId)
    {
        await using var db = Db();
        var o = await db.PurchaseOrders.FirstAsync(x => x.Id == orderId);
        if (o.Status != "Draft") throw new DomainRuleException("Only a draft order can be confirmed.");
        o.Status = "Confirmed";
        await db.SaveChangesAsync();
        return o;
    }

    /// <summary>Goods arriving: stock goes up at the order price, and the quantity is capped by the receipt tolerance.</summary>
    public async Task<GoodsReceipt> ReceiveAsync(Guid orderId, DateOnly date, IEnumerable<(Guid OrderLineId, decimal Quantity)> lines)
    {
        await using var db = Db();
        var o = await db.PurchaseOrders.FirstAsync(x => x.Id == orderId);
        if (o.Status != "Confirmed" && o.Status != "PartiallyReceived") throw new DomainRuleException("Only a confirmed order can be received.");
        var tolerance = await ReceiptTolerancePctAsync();
        var orderLines = await db.PurchaseOrderLines.Where(x => x.OrderId == orderId).ToListAsync();
        var receipt = new GoodsReceipt { TenantId = TenantId, OrderId = orderId, Date = date };
        receipt.Number = "GRN-" + ((await db.GoodsReceipts.CountAsync()) + 1).ToString("D5");
        var picked = new List<(PurchaseOrderLine line, decimal qty)>();
        foreach (var (lineId, qty) in lines)
        {
            var ol = orderLines.FirstOrDefault(x => x.Id == lineId) ?? throw new DomainRuleException("That line is not on this order.");
            if (qty <= 0) throw new DomainRuleException("A receipt quantity must be greater than zero.");
            var allowed = Money.Round(ol.Quantity * (1 + tolerance / 100m));
            if (ol.ReceivedQty + qty > allowed + 0.00005m)
                throw new DomainRuleException($"Only {allowed - ol.ReceivedQty:0.####} of {ol.Description} may still arrive at a {tolerance:0.##}% tolerance.");
            picked.Add((ol, qty));
        }
        if (picked.Count == 0) throw new DomainRuleException("A receipt needs at least one line.");
        db.GoodsReceipts.Add(receipt);
        foreach (var (ol, qty) in picked)
        {
            db.GoodsReceiptLines.Add(new GoodsReceiptLine { TenantId = TenantId, ReceiptId = receipt.Id, OrderLineId = ol.Id, Quantity = qty });
            if (ol.ItemId != null && ol.WarehouseId != null)
                await _inv.ReceiveAsync(ol.ItemId.Value, ol.WarehouseId.Value, date, qty, ol.UnitPrice, receipt.Number);
            ol.ReceivedQty += qty;
        }
        o.Status = orderLines.All(l => l.ReceivedQty >= l.Quantity) ? "Received" : "PartiallyReceived";
        await db.SaveChangesAsync();
        return receipt;
    }

    /// <summary>
    /// Bills what has been received and not yet billed. The received value is the three-way match: order price against
    /// received quantity against the bill, and a bill that differs beyond the tolerance is flagged on the bill itself.
    /// </summary>
    public async Task<(SupplierBill Bill, string? Warning)> BillOrderAsync(Guid orderId, DateOnly date, string supplierInvoiceNo,
        decimal vatRate, decimal withholdingRate, decimal? billedNet = null)
    {
        await using var db = Db();
        var o = await db.PurchaseOrders.FirstAsync(x => x.Id == orderId);
        if (o.Status == "Draft" || o.Status == "Confirmed") throw new DomainRuleException("Receive the order before billing it.");
        var lines = await db.PurchaseOrderLines.Where(x => x.OrderId == orderId).ToListAsync();
        var todo = lines.Where(l => l.ReceivedQty - l.BilledQty > 0.00005m).ToList();
        if (todo.Count == 0) throw new DomainRuleException($"Nothing on {o.Number} is received and waiting to be billed.");
        var receivedValue = Money.Round(todo.Sum(l => (l.ReceivedQty - l.BilledQty) * l.UnitPrice));
        var net = billedNet ?? receivedValue;
        var result = await _bills.RecordBillAsync(o.SupplierId, supplierInvoiceNo, date, net, vatRate, withholdingRate);
        var tolerance = await MatchToleranceAsync();
        string? warning = result.Warning;
        var difference = Money.Round(net - receivedValue);
        if (Math.Abs(difference) > tolerance)
        {
            warning = $"Three-way match mismatch: billed {net:N2} against a received value of {receivedValue:N2} on {o.Number}.";
            await using var db2 = Db();
            var bill = await db2.SupplierBills.FirstAsync(x => x.Id == result.Bill.Id);
            bill.MatchStatus = "Mismatch";
            await db2.SaveChangesAsync();
        }
        else
        {
            await using var db3 = Db();
            var bill = await db3.SupplierBills.FirstAsync(x => x.Id == result.Bill.Id);
            bill.MatchStatus = "Matched";
            await db3.SaveChangesAsync();
        }
        foreach (var l in todo) l.BilledQty = l.ReceivedQty;
        o.Status = lines.All(l => l.BilledQty >= l.Quantity) ? "Closed" : o.Status;
        await db.SaveChangesAsync();
        return (result.Bill, warning);
    }
}
