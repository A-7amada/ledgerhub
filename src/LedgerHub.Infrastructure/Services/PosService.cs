using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Services;

/// <summary>LH-149: one line of a counter sale.</summary>
public record PosLine(Guid ItemId, decimal Quantity, decimal UnitPrice, decimal TaxRate, decimal DiscountPct = 0m);

/// <summary>LH-149: what a counter sale produced.</summary>
public record PosSale(Guid InvoiceId, string Number, decimal Total, Guid ReceiptId);

/// <summary>LH-150: one line on a printed receipt.</summary>
public record PosReceiptLine(string Description, decimal Quantity, decimal UnitPrice, decimal Net, decimal Tax);

/// <summary>LH-150: what the customer takes away.</summary>
public record PosReceipt(string Number, DateOnly Date, string Customer, IReadOnlyList<PosReceiptLine> Lines, decimal Net, decimal Tax, decimal Total);

/// <summary>LH-149. A counter sale in one step: post the invoice, issue the stock, take the cash and allocate it.
/// The approval control is not bypassed: a sale over the threshold stops and says so.</summary>
public class PosService : TenantService
{
    public PosService(TenantDbFactory f, Guid tenantId, Guid? userId = null) : base(f, tenantId, userId) { }

    public async Task<PosSale> SellAsync(Guid customerId, Guid warehouseId, DateOnly date, IReadOnlyList<PosLine> lines,
        string cashAccount = "1000")
    {
        if (customerId == Guid.Empty) throw new Domain.Master.DomainRuleException("A counter sale needs a customer.");
        if (warehouseId == Guid.Empty) throw new Domain.Master.DomainRuleException("A counter sale needs a warehouse.");
        if (lines is null || lines.Count == 0) throw new Domain.Master.DomainRuleException("A counter sale needs at least one line.");
        if (lines.Any(l => l.Quantity <= 0)) throw new Domain.Master.DomainRuleException("A quantity must be more than zero.");
        if (lines.Any(l => l.UnitPrice < 0)) throw new Domain.Master.DomainRuleException("A price cannot be negative.");

        await using (var db = Db())
        {
            var ids = lines.Select(l => l.ItemId).Distinct().ToList();
            var known = await db.Items.Where(i => ids.Contains(i.Id)).Select(i => i.Id).ToListAsync();
            var missing = ids.Except(known).ToList();
            if (missing.Count > 0) throw new Domain.Master.DomainRuleException($"Unknown item {missing[0]}.");
        }

        var sales = new SalesService(F, TenantId, UserId);
        var inputs = lines.Select(l => new InvoiceLineInput("Counter sale", l.Quantity, l.UnitPrice, l.DiscountPct, l.TaxRate / 100m)).ToList();
        var invoice = await sales.CreateDraftAsync(customerId, date, inputs);
        var submitted = await sales.SubmitAsync(invoice.Id, UserId ?? Guid.Empty);
        if (submitted.Status != "Posted")
            throw new Domain.Master.DomainRuleException(
                $"Sale {submitted.Number} is over the approval threshold and is waiting for approval ({submitted.Status}); nothing was issued or collected.");

        // SubmitAsync posts the invoice itself when no approval chain applies.
        var posted = submitted;
        var inventory = new InventoryService(F, TenantId, UserId);
        foreach (var line in lines)
            await inventory.IssueAsync(line.ItemId, warehouseId, date, line.Quantity, posted.Number);

        var receipt = await sales.ReceiveAsync(customerId, date, posted.Total, cashAccount);
        await sales.AllocateAsync(receipt.Id, posted.Id, posted.Total);
        return new PosSale(posted.Id, posted.Number, posted.Total, receipt.Id);
    }

    /// <summary>LH-150. The printable receipt for a counter sale, or null when the invoice is not in this company.</summary>
    public async Task<PosReceipt?> ReceiptAsync(Guid invoiceId)
    {
        await using var db = Db();
        var inv = await db.SalesInvoices.AsNoTracking().FirstOrDefaultAsync(i => i.Id == invoiceId);
        if (inv == null) return null;
        var customer = await db.Parties.AsNoTracking().Where(p => p.Id == inv.CustomerId)
            .Select(p => p.Code + " " + p.Name).FirstOrDefaultAsync() ?? "";
        var lines = await db.SalesInvoiceLines.AsNoTracking().Where(l => l.InvoiceId == inv.Id).OrderBy(l => l.Id)
            .Select(l => new PosReceiptLine(l.Description, l.Quantity, l.UnitPrice, l.Net, l.TaxAmount)).ToListAsync();
        return new PosReceipt(inv.Number, inv.Date, customer, lines, inv.Net, inv.Tax, inv.Total);
    }
}
