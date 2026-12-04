using LedgerHub.Domain.Ledger;
using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Services;

/// <summary>
/// LH-063 returns and credit notes. A return posts its own reversal journal for the value it gives back and, when a
/// line names an item and warehouse, moves the goods back in (sales return) or out (purchase return) at cost.
/// </summary>
public class ReturnService : TenantService
{
    private readonly LedgerService _gl;
    public ReturnService(TenantDbFactory f, Guid t, Guid? u = null) : base(f, t, u) { _gl = new LedgerService(f, t, u); }

    public record Line(Guid? ItemId, Guid? WarehouseId, decimal Quantity, decimal UnitPrice, decimal TaxRate);

    private static (ReturnDocument doc, List<ReturnLine> lines) Build(IEnumerable<Line> input, string kind, Guid documentId, DateOnly date, string reason)
    {
        var doc = new ReturnDocument { Kind = kind, DocumentId = documentId, Date = date, Reason = reason ?? "" };
        var lines = new List<ReturnLine>();
        foreach (var l in input)
        {
            if (l.Quantity <= 0) throw new DomainRuleException("Return quantity must be greater than zero.");
            if (l.UnitPrice < 0) throw new DomainRuleException("Return unit price cannot be negative.");
            var net = Money.Round(l.Quantity * l.UnitPrice);
            var tax = Money.Round(net * l.TaxRate);
            doc.Net += net; doc.Tax += tax;
            lines.Add(new ReturnLine { ReturnId = doc.Id, ItemId = l.ItemId, WarehouseId = l.WarehouseId, Quantity = l.Quantity,
                UnitPrice = l.UnitPrice, TaxRate = l.TaxRate, Net = net, Tax = tax });
        }
        if (lines.Count == 0) throw new DomainRuleException("A return needs at least one line.");
        doc.Net = Money.Round(doc.Net); doc.Tax = Money.Round(doc.Tax);
        doc.Total = doc.Net + doc.Tax;
        return (doc, lines);
    }

    /// <summary>Goods back from a customer against a posted invoice: Dr revenue + VAT, Cr receivable, and the stock comes back at cost.</summary>
    public async Task<ReturnDocument> SalesReturnAsync(Guid invoiceId, DateOnly date, string reason, IEnumerable<Line> lines)
    {
        await using var db = Db();
        var inv = await db.SalesInvoices.FirstAsync(x => x.Id == invoiceId);
        if (inv.Status != "Posted") throw new DomainRuleException("Only posted invoices can be returned.");
        var (doc, rows) = Build(lines, "sales", invoiceId, date, reason);
        var already = await db.ReturnDocuments.Where(r => r.Kind == "sales" && r.DocumentId == invoiceId)
            .SumAsync(r => (decimal?)r.Total) ?? 0m;
        if (already + doc.Total > inv.Total + 0.005m)
            throw new DomainRuleException($"Return total {doc.Total:N2} is more than the {inv.Total - already:N2} left on invoice {inv.Number}.");
        var net = Money.Round(doc.Net * inv.Rate);
        var tax = Money.Round(doc.Tax * inv.Rate);
        var gl = new List<PostingLine> { new("4000", net, 0), new("1100", 0, net + tax) };
        if (tax > 0) gl.Add(new PostingLine("2200", tax, 0));
        doc.Number = "SR-" + ((await db.ReturnDocuments.CountAsync(r => r.Kind == "sales")) + 1).ToString("D5");
        doc.JournalId = (await _gl.PostAsync(date, $"Sales return {doc.Number} against {inv.Number}", gl, "sales_return", doc.Id)).Id;
        doc.TenantId = TenantId;
        db.ReturnDocuments.Add(doc);
        foreach (var r in rows) { r.TenantId = TenantId; db.ReturnLines.Add(r); }
        await db.SaveChangesAsync();
        await MoveStockAsync(db, rows, date, doc, inwards: true);
        return doc;
    }

    /// <summary>Goods back to a supplier against a recorded bill: Dr payable (and withholding), Cr expense + input VAT, and the stock leaves at cost.</summary>
    public async Task<ReturnDocument> PurchaseReturnAsync(Guid billId, DateOnly date, string reason, IEnumerable<Line> lines)
    {
        await using var db = Db();
        var bill = await db.SupplierBills.FirstAsync(x => x.Id == billId);
        var (doc, rows) = Build(lines, "purchase", billId, date, reason);
        var already = await db.ReturnDocuments.Where(r => r.Kind == "purchase" && r.DocumentId == billId)
            .SumAsync(r => (decimal?)r.Total) ?? 0m;
        var gross = bill.Net + bill.Vat;
        if (already + doc.Total > gross + 0.005m)
            throw new DomainRuleException($"Return total {doc.Total:N2} is more than the {gross - already:N2} left on bill {bill.SupplierInvoiceNo}.");
        var whRate = bill.Net > 0 ? bill.Withholding / bill.Net : 0m;
        var wh = Money.Round(doc.Net * whRate);
        var gl = new List<PostingLine> { new("2000", doc.Net + doc.Tax - wh, 0), new("5100", 0, doc.Net) };
        if (doc.Tax > 0) gl.Add(new PostingLine("1200", 0, doc.Tax));
        if (wh > 0) gl.Add(new PostingLine("2300", wh, 0));
        doc.Number = "PR-" + ((await db.ReturnDocuments.CountAsync(r => r.Kind == "purchase")) + 1).ToString("D5");
        doc.JournalId = (await _gl.PostAsync(date, $"Purchase return {doc.Number} against bill {bill.SupplierInvoiceNo}", gl, "purchase_return", doc.Id)).Id;
        doc.TenantId = TenantId;
        db.ReturnDocuments.Add(doc);
        foreach (var r in rows) { r.TenantId = TenantId; db.ReturnLines.Add(r); }
        await db.SaveChangesAsync();
        await MoveStockAsync(db, rows, date, doc, inwards: false);
        return doc;
    }

    private async Task MoveStockAsync(AppDbContext db, List<ReturnLine> rows, DateOnly date, ReturnDocument doc, bool inwards)
    {
        var inv = new InventoryService(F, TenantId, UserId);
        foreach (var r in rows.Where(x => x.ItemId != null && x.WarehouseId != null))
        {
            var move = inwards
                ? await inv.ReturnInAsync(r.ItemId!.Value, r.WarehouseId!.Value, date, r.Quantity, 0m, doc.Number)
                : await inv.ReturnOutAsync(r.ItemId!.Value, r.WarehouseId!.Value, date, r.Quantity, doc.Number);
            doc.StockJournalId ??= move.JournalId;
        }
        var stored = await db.ReturnDocuments.FirstAsync(x => x.Id == doc.Id);
        stored.StockJournalId = doc.StockJournalId;
        await db.SaveChangesAsync();
    }
}
