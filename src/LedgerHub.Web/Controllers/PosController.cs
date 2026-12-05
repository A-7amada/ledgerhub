using LedgerHub.Application;
using LedgerHub.Domain.Identity;
using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Persistence;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Web.Controllers;

/// <summary>LH-149: the counter screen. One step posts the invoice, issues the stock and takes the cash.</summary>
[RequirePermission(Permissions.FinanceView)]
public class PosController : Controller
{
    private readonly TenantDbFactory _f; private readonly ITenantContext _c;
    public PosController(TenantDbFactory f, ITenantContext c) { _f = f; _c = c; }

    public async Task<IActionResult> Index()
    {
        await using var db = _f.Create(_c.TenantId!.Value, _c.UserId);
        ViewBag.Customers = await db.Parties.AsNoTracking().Where(p => p.Kind == "Customer").OrderBy(p => p.Code).ToListAsync();
        ViewBag.Warehouses = await db.Warehouses.AsNoTracking().OrderBy(w => w.Code).ToListAsync();
        ViewBag.Items = await db.Items.AsNoTracking().OrderBy(i => i.Code).ToListAsync();
        ViewBag.Today = DateOnly.FromDateTime(DateTime.UtcNow);
        // LH-153: invoice numbers are text, so ordering by them puts INV-100010 under INV-99999. The database
        // orders by date and then by text to keep the query small, and the newest window is re-ordered here by the
        // number's numeric part. A window of 100 is more than one counter ever posts in a day.
        var recent = await db.SalesInvoices.AsNoTracking().Where(i => i.Status == "Posted" || i.Status == "PendingApproval")
            .OrderByDescending(i => i.Date).ThenByDescending(i => i.Number).Take(100)
            .Select(i => new { i.Id, i.Number, i.Date, i.Total, i.Status }).ToListAsync();
        ViewBag.Waiting = await new PosService(_f, _c.TenantId!.Value, _c.UserId).WaitingAsync();
        ViewBag.Recent = recent
            .OrderByDescending(i => i.Date)
            .ThenByDescending(i => NumberRank(i.Number))
            .Take(10).ToList();
        return View();
    }

    /// <summary>LH-153: the numeric part of an invoice number, so INV-100010 sorts after INV-99999; a number in
    /// another shape ranks below every numbered invoice instead of breaking the list.</summary>
    public static long NumberRank(string? number)
    {
        if (string.IsNullOrEmpty(number)) return long.MinValue;
        var digits = new string(number.Where(char.IsDigit).ToArray());
        return long.TryParse(digits, out var n) ? n : long.MinValue;
    }

    /// <summary>LH-150: the printable receipt for a counter sale.</summary>
    public async Task<IActionResult> Receipt(Guid id)
    {
        var r = await new PosService(_f, _c.TenantId!.Value, _c.UserId).ReceiptAsync(id);
        if (r == null) return NotFound();
        return View(r);
    }

    /// <summary>LH-152: finish a counter sale that stopped at the approval threshold, once it is approved.</summary>
    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> Finish(Guid invoiceId)
    {
        try
        {
            var sale = await new PosService(_f, _c.TenantId!.Value, _c.UserId).FinishAsync(invoiceId);
            TempData["Ok"] = "Sale " + sale.Number + " finished for " + sale.Total.ToString("N2") + ".";
            TempData["LastSale"] = sale.InvoiceId.ToString();
        }
        catch (Exception ex) when (ex is DomainRuleException || ex is InvalidOperationException) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> Sell(Guid customerId, Guid warehouseId, DateOnly date, decimal taxRate,
        Guid[] itemId, decimal[] qty, decimal[] price)
    {
        try
        {
            var lines = new List<PosLine>();
            for (var i = 0; i < itemId.Length; i++)
                if (i < qty.Length && qty[i] > 0)
                    lines.Add(new PosLine(itemId[i], qty[i], i < price.Length ? price[i] : 0m, taxRate));
            var sale = await new PosService(_f, _c.TenantId!.Value, _c.UserId).SellAsync(customerId, warehouseId, date, lines);
            TempData["Ok"] = "Sale " + sale.Number + " posted for " + sale.Total.ToString("N2") + ".";
            TempData["LastSale"] = sale.InvoiceId.ToString();
        }
        catch (Exception ex) when (ex is DomainRuleException || ex is InvalidOperationException) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }
}
