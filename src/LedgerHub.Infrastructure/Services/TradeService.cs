using System.Globalization;
using LedgerHub.Domain.Ledger;
using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Services;

public record TradeLine(Guid? ItemId, Guid? WarehouseId, string Description, decimal Quantity, decimal UnitPrice, decimal DiscountPct, decimal TaxRate);

/// <summary>
/// LH-060 trade flow: quote, order, delivery, invoice. An order can be filled by several deliveries, and only what
/// has actually been delivered can be invoiced. A whole-order discount above the tenant limit goes to the approval chain.
/// </summary>
public class TradeService : TenantService
{
    private readonly ApprovalService _approvals;
    private readonly SalesService _sales;
    private readonly InventoryService _inv;

    public TradeService(TenantDbFactory f, Guid t, Guid? u = null) : base(f, t, u)
    {
        _approvals = new ApprovalService(f, t, u);
        _sales = new SalesService(f, t, u);
        _inv = new InventoryService(f, t, u);
    }

    public const string DiscountLimitKey = "sales.discount.limit.pct";

    /// <summary>The tenant's order-discount limit in percent, 10 unless set.</summary>
    public async Task<decimal> DiscountLimitAsync()
    {
        await using var db = Db();
        var v = await db.TenantSettings.AsNoTracking().Where(s => s.Key == DiscountLimitKey).Select(s => s.Value).FirstOrDefaultAsync();
        return decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : 10m;
    }

    private static (decimal net, decimal tax) LineTotal(TradeLine l, decimal orderDiscountPct)
    {
        if (l.Quantity <= 0) throw new DomainRuleException("A line quantity must be greater than zero.");
        if (l.UnitPrice < 0) throw new DomainRuleException("A line price cannot be negative.");
        var net = Money.Round(l.Quantity * l.UnitPrice * (1 - l.DiscountPct / 100m) * (1 - orderDiscountPct / 100m));
        return (net, Money.Round(net * l.TaxRate));
    }

    public async Task<PriceList> AddPriceListAsync(string name, DateOnly from, DateOnly to, IEnumerable<(Guid ItemId, decimal UnitPrice)> prices, string currency = "EGP")
    {
        if (to < from) throw new DomainRuleException("A price list cannot end before it starts.");
        await using var db = Db();
        var pl = new PriceList { TenantId = TenantId, Name = name, ValidFrom = from, ValidTo = to, CurrencyCode = currency };
        db.PriceLists.Add(pl);
        foreach (var p in prices)
        {
            if (p.UnitPrice < 0) throw new DomainRuleException("A price cannot be negative.");
            db.PriceListLines.Add(new PriceListLine { TenantId = TenantId, PriceListId = pl.Id, ItemId = p.ItemId, UnitPrice = p.UnitPrice });
        }
        await db.SaveChangesAsync();
        return pl;
    }

    /// <summary>The price that applies on a date. When two lists cover the day, the later one wins.</summary>
    public async Task<decimal?> PriceOnAsync(Guid itemId, DateOnly date)
    {
        await using var db = Db();
        return await db.PriceListLines.AsNoTracking()
            .Join(db.PriceLists.AsNoTracking(), l => l.PriceListId, p => p.Id, (l, p) => new { l, p })
            .Where(x => x.l.ItemId == itemId && x.p.ValidFrom <= date && x.p.ValidTo >= date)
            .OrderByDescending(x => x.p.ValidFrom)
            .Select(x => (decimal?)x.l.UnitPrice)
            .FirstOrDefaultAsync();
    }

    public async Task<Quote> CreateQuoteAsync(Guid customerId, DateOnly date, DateOnly validUntil, IEnumerable<TradeLine> lines)
    {
        if (validUntil < date) throw new DomainRuleException("A quote cannot expire before its own date.");
        await using var db = Db();
        var q = new Quote { TenantId = TenantId, CustomerId = customerId, Date = date, ValidUntil = validUntil };
        q.Number = "QTN-" + ((await db.Quotes.CountAsync()) + 1).ToString("D5");
        foreach (var l in lines)
        {
            var (net, tax) = LineTotal(l, 0);
            db.QuoteLines.Add(new QuoteLine { TenantId = TenantId, QuoteId = q.Id, ItemId = l.ItemId, Description = l.Description,
                Quantity = l.Quantity, UnitPrice = l.UnitPrice, DiscountPct = l.DiscountPct, TaxRate = l.TaxRate, Net = net, Tax = tax });
            q.Net += net; q.Tax += tax;
        }
        if (q.Net <= 0) throw new DomainRuleException("A quote needs at least one line with a value.");
        q.Total = q.Net + q.Tax;
        db.Quotes.Add(q);
        await db.SaveChangesAsync();
        return q;
    }

    public async Task<Quote> SendQuoteAsync(Guid quoteId)
    {
        await using var db = Db();
        var q = await db.Quotes.FirstAsync(x => x.Id == quoteId);
        if (q.Status != "Draft") throw new DomainRuleException("Only a draft quote can be sent.");
        q.Status = "Sent";
        await db.SaveChangesAsync();
        return q;
    }

    public async Task<Quote> AcceptQuoteAsync(Guid quoteId, DateOnly on)
    {
        await using var db = Db();
        var q = await db.Quotes.FirstAsync(x => x.Id == quoteId);
        if (q.Status != "Sent") throw new DomainRuleException("Only a sent quote can be accepted.");
        if (on > q.ValidUntil)
        {
            q.Status = "Expired";
            await db.SaveChangesAsync();
            throw new DomainRuleException($"Quote {q.Number} expired on {q.ValidUntil:yyyy-MM-dd}.");
        }
        q.Status = "Accepted";
        await db.SaveChangesAsync();
        return q;
    }

    /// <summary>Quote to order: the accepted quote is copied onto a draft order. The warehouse is where the goods will leave from.</summary>
    public async Task<SalesOrder> OrderFromQuoteAsync(Guid quoteId, Guid? warehouseId = null)
    {
        await using var db = Db();
        var q = await db.Quotes.FirstAsync(x => x.Id == quoteId);
        if (q.Status != "Accepted") throw new DomainRuleException("Only an accepted quote becomes an order.");
        var ql = await db.QuoteLines.Where(x => x.QuoteId == quoteId).OrderBy(x => x.Description).ToListAsync();
        var o = new SalesOrder { TenantId = TenantId, CustomerId = q.CustomerId, QuoteId = q.Id, Date = q.Date };
        o.Number = "SO-" + ((await db.SalesOrders.CountAsync()) + 1).ToString("D5");
        db.SalesOrders.Add(o);
        foreach (var l in ql)
            db.SalesOrderLines.Add(new SalesOrderLine { TenantId = TenantId, OrderId = o.Id, ItemId = l.ItemId, WarehouseId = warehouseId, Description = l.Description,
                Quantity = l.Quantity, UnitPrice = l.UnitPrice, DiscountPct = l.DiscountPct, TaxRate = l.TaxRate, Net = l.Net, Tax = l.Tax });
        o.Net = q.Net; o.Tax = q.Tax; o.Total = q.Total;
        q.Status = "Ordered"; q.OrderId = o.Id;
        await db.SaveChangesAsync();
        return o;
    }

    public async Task<SalesOrder> SetOrderDiscountAsync(Guid orderId, decimal discountPct)
    {
        if (discountPct < 0 || discountPct >= 100) throw new DomainRuleException("A discount must be at least 0 and less than 100 percent.");
        await using var db = Db();
        var o = await db.SalesOrders.FirstAsync(x => x.Id == orderId);
        if (o.Status != "Draft") throw new DomainRuleException("Only a draft order can be discounted.");
        var lines = await db.SalesOrderLines.Where(x => x.OrderId == orderId).ToListAsync();
        var inputs = lines.Select(l => new TradeLine(l.ItemId, l.WarehouseId, l.Description, l.Quantity, l.UnitPrice, l.DiscountPct, l.TaxRate)).ToList();
        o.DiscountPct = discountPct; o.Net = 0; o.Tax = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            var (net, tax) = LineTotal(inputs[i], discountPct);
            lines[i].Net = net; lines[i].Tax = tax;
            o.Net += net; o.Tax += tax;
        }
        o.Total = o.Net + o.Tax;
        await db.SaveChangesAsync();
        return o;
    }

    /// <summary>Confirming an order with a discount over the limit routes it to the approval chain instead.</summary>
    public async Task<SalesOrder> ConfirmAsync(Guid orderId, Guid requesterId)
    {
        await using var db = Db();
        var o = await db.SalesOrders.FirstAsync(x => x.Id == orderId);
        if (o.Status != "Draft") throw new DomainRuleException("Only a draft order can be confirmed.");
        var limit = await DiscountLimitAsync();
        if (o.DiscountPct > limit)
        {
            var req = await _approvals.SubmitAsync("sales_order", o.Id, o.Total, requesterId);
            if (req == null) throw new DomainRuleException($"A {o.DiscountPct:0.##}% discount is over the {limit:0.##}% limit and no approval chain is set up for sales_order.");
            o.ApprovalRequestId = req.Id;
            o.Status = "PendingApproval";
            await db.SaveChangesAsync();
            return o;
        }
        o.Status = "Confirmed";
        await db.SaveChangesAsync();
        return o;
    }

    public async Task<SalesOrder> PostApprovedAsync(Guid orderId)
    {
        await using var db = Db();
        var o = await db.SalesOrders.FirstAsync(x => x.Id == orderId);
        var st = await db.ApprovalRequests.Where(r => r.Id == o.ApprovalRequestId).Select(r => r.Status).FirstOrDefaultAsync();
        if (o.Status != "PendingApproval" || st != Domain.Workflow.ApprovalStatus.Approved) throw new DomainRuleException("The order is not approved.");
        o.Status = "Confirmed";
        await db.SaveChangesAsync();
        return o;
    }

    /// <summary>A delivery of some or all of the order. Goods leave stock at average cost.</summary>
    public async Task<DeliveryNote> DeliverAsync(Guid orderId, DateOnly date, IEnumerable<(Guid OrderLineId, decimal Quantity)> lines)
    {
        await using var db = Db();
        var o = await db.SalesOrders.FirstAsync(x => x.Id == orderId);
        if (o.Status != "Confirmed" && o.Status != "PartiallyDelivered") throw new DomainRuleException("Only a confirmed order can be delivered.");
        var orderLines = await db.SalesOrderLines.Where(x => x.OrderId == orderId).ToListAsync();
        var note = new DeliveryNote { TenantId = TenantId, OrderId = orderId, Date = date };
        note.Number = "DN-" + ((await db.DeliveryNotes.CountAsync()) + 1).ToString("D5");
        var picked = new List<(SalesOrderLine line, decimal qty)>();
        foreach (var (lineId, qty) in lines)
        {
            var ol = orderLines.FirstOrDefault(x => x.Id == lineId) ?? throw new DomainRuleException("That line is not on this order.");
            if (qty <= 0) throw new DomainRuleException("A delivery quantity must be greater than zero.");
            var remaining = ol.Quantity - ol.DeliveredQty;
            if (qty > remaining + 0.00005m) throw new DomainRuleException($"Only {remaining:0.####} of {ol.Description} is still to deliver.");
            picked.Add((ol, qty));
        }
        if (picked.Count == 0) throw new DomainRuleException("A delivery needs at least one line.");
        db.DeliveryNotes.Add(note);
        foreach (var (ol, qty) in picked)
        {
            db.DeliveryLines.Add(new DeliveryLine { TenantId = TenantId, DeliveryId = note.Id, OrderLineId = ol.Id, Quantity = qty });
            if (ol.ItemId != null && ol.WarehouseId != null) await _inv.IssueAsync(ol.ItemId.Value, ol.WarehouseId.Value, date, qty, note.Number);
            ol.DeliveredQty += qty;
        }
        o.Status = orderLines.All(l => l.DeliveredQty >= l.Quantity) ? "Delivered" : "PartiallyDelivered";
        await db.SaveChangesAsync();
        return note;
    }

    /// <summary>Invoices whatever is delivered and not yet invoiced, so a part-delivered order bills in instalments.</summary>
    public async Task<SalesInvoice> InvoiceAsync(Guid orderId, DateOnly date, Guid requesterId)
    {
        await using var db = Db();
        var o = await db.SalesOrders.FirstAsync(x => x.Id == orderId);
        if (o.Status == "Draft" || o.Status == "PendingApproval") throw new DomainRuleException("Confirm the order before invoicing it.");
        if (o.Status == "Invoiced") throw new DomainRuleException($"Order {o.Number} is already fully invoiced.");
        var lines = await db.SalesOrderLines.Where(x => x.OrderId == orderId).ToListAsync();
        var todo = lines.Where(l => l.DeliveredQty - l.InvoicedQty > 0.00005m).ToList();
        if (todo.Count == 0) throw new DomainRuleException("Nothing on this order is delivered and waiting to be invoiced.");
        var inputs = todo.Select(l => new InvoiceLineInput(l.Description, l.DeliveredQty - l.InvoicedQty, l.UnitPrice,
            CombinedDiscount(l.DiscountPct, o.DiscountPct), l.TaxRate)).ToList();
        var inv = await _sales.CreateDraftAsync(o.CustomerId, date, inputs);
        inv = await _sales.SubmitAsync(inv.Id, requesterId);
        foreach (var l in todo) l.InvoicedQty = l.DeliveredQty;
        o.Status = lines.All(l => l.InvoicedQty >= l.Quantity) ? "Invoiced"
            : lines.All(l => l.DeliveredQty >= l.Quantity) ? "Delivered" : "PartiallyDelivered";
        await db.SaveChangesAsync();
        return inv;
    }

    private static decimal CombinedDiscount(decimal linePct, decimal orderPct)
        => Money.Round(100m * (1 - (1 - linePct / 100m) * (1 - orderPct / 100m)));
}
