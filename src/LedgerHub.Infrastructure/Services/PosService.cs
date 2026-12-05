using System.Text.Json;
using LedgerHub.Domain.Ledger;
using LedgerHub.Domain.Master;
using LedgerHub.Domain.Workflow;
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
        {
            // LH-152: remember what was rung, so the cashier can finish the sale from the counter once it is approved.
            await using (var db = Db())
            {
                db.PosTickets.Add(new PosTicket
                {
                    TenantId = TenantId, InvoiceId = submitted.Id, WarehouseId = warehouseId,
                    CashAccount = cashAccount, LinesJson = JsonSerializer.Serialize(lines),
                });
                await db.SaveChangesAsync();
            }
            throw new Domain.Master.DomainRuleException(
                $"Sale {submitted.Number} is over the approval threshold and is waiting for approval ({submitted.Status}); nothing was issued or collected. It is listed on the counter screen, so it can be finished there once it is approved.");
        }

        // SubmitAsync posts the invoice itself when no approval chain applies.
        var posted = submitted;
        var inventory = new InventoryService(F, TenantId, UserId);
        foreach (var line in lines)
            await inventory.IssueAsync(line.ItemId, warehouseId, date, line.Quantity, posted.Number);

        var receipt = await sales.ReceiveAsync(customerId, date, posted.Total, cashAccount);
        await sales.AllocateAsync(receipt.Id, posted.Id, posted.Total);
        return new PosSale(posted.Id, posted.Number, posted.Total, receipt.Id);
    }

    /// <summary>LH-152. One counter sale waiting at the approval threshold, as the counter screen lists it.</summary>
    public record PosWaiting(Guid InvoiceId, string Number, string Customer, decimal Total, string Status, DateTime CreatedUtc);

    /// <summary>LH-152. The sales waiting for approval, with the state of that approval.</summary>
    public async Task<IReadOnlyList<PosWaiting>> WaitingAsync()
    {
        await using var db = Db();
        var tickets = await db.PosTickets.AsNoTracking().OrderBy(t => t.CreatedUtc).ToListAsync();
        if (tickets.Count == 0) return Array.Empty<PosWaiting>();
        var ids = tickets.Select(t => t.InvoiceId).ToList();
        var invoices = await db.SalesInvoices.AsNoTracking().Where(i => ids.Contains(i.Id)).ToListAsync();
        var customers = await db.Parties.AsNoTracking().Where(p => invoices.Select(i => i.CustomerId).Contains(p.Id))
            .Select(p => new { p.Id, Label = p.Code + " " + p.Name }).ToListAsync();
        var approvals = await db.ApprovalRequests.AsNoTracking()
            .Where(r => r.DocType == "sales_invoice" && ids.Contains(r.DocId))
            .Select(r => new { r.DocId, r.Status }).ToListAsync();
        var rows = new List<PosWaiting>();
        foreach (var t in tickets)
        {
            var inv = invoices.FirstOrDefault(i => i.Id == t.InvoiceId);
            if (inv == null) continue;
            var approval = approvals.FirstOrDefault(a => a.DocId == inv.Id)?.Status ?? inv.Status;
            var customer = customers.FirstOrDefault(c => c.Id == inv.CustomerId)?.Label ?? "";
            rows.Add(new PosWaiting(inv.Id, inv.Number, customer, inv.Total, approval, t.CreatedUtc));
        }
        return rows;
    }

    /// <summary>LH-152. Finishes a counter sale that stopped at the approval threshold: posts the approved invoice,
    /// issues the stock that was rung and takes the cash into the till, exactly like a sale under the threshold.</summary>
    public async Task<PosSale> FinishAsync(Guid invoiceId)
    {
        PosTicket? ticket;
        await using (var db = Db())
            ticket = await db.PosTickets.FirstOrDefaultAsync(t => t.InvoiceId == invoiceId);
        if (ticket == null) throw new Domain.Master.DomainRuleException("That sale is not waiting at the counter.");

        await using (var db = Db())
        {
            var inv = await db.SalesInvoices.AsNoTracking().FirstAsync(i => i.Id == invoiceId);
            if (inv.Status == "Posted") throw new Domain.Master.DomainRuleException($"Sale {inv.Number} is already posted.");
            if (inv.Status != "PendingApproval")
                throw new Domain.Master.DomainRuleException($"Sale {inv.Number} is {inv.Status} and cannot be finished from the counter.");
            var status = await db.ApprovalRequests.AsNoTracking()
                .Where(r => r.Id == inv.ApprovalRequestId).Select(r => r.Status).FirstOrDefaultAsync();
            if (status != ApprovalStatus.Approved)
                throw new Domain.Master.DomainRuleException(
                    $"Sale {inv.Number} is {status ?? "still waiting"} on its approval; nothing was issued or collected.");
        }

        var sales = new SalesService(F, TenantId, UserId);
        var posted = await sales.PostApprovedAsync(invoiceId);
        var lines = JsonSerializer.Deserialize<List<PosLine>>(ticket.LinesJson) ?? new List<PosLine>();
        var inventory = new InventoryService(F, TenantId, UserId);
        foreach (var line in lines)
            await inventory.IssueAsync(line.ItemId, ticket.WarehouseId, posted.Date, line.Quantity, posted.Number);
        var receipt = await sales.ReceiveAsync(posted.CustomerId, posted.Date, posted.Total, ticket.CashAccount);
        await sales.AllocateAsync(receipt.Id, posted.Id, posted.Total);
        await using (var db = Db())
        {
            var done = await db.PosTickets.FirstAsync(t => t.Id == ticket.Id);
            db.PosTickets.Remove(done);
            await db.SaveChangesAsync();
        }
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
