using LedgerHub.Application;
using LedgerHub.Domain.Identity;
using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Persistence;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Web.Controllers;

/// <summary>Sales invoice screen: customers, draft invoices, submit (approval chain applies), post once approved.</summary>
[RequirePermission(Permissions.FinanceView)]
public class SalesController : Controller
{
    private readonly TenantDbFactory _f; private readonly ITenantContext _c;
    public SalesController(TenantDbFactory f, ITenantContext c) { _f = f; _c = c; }
    private SalesService Svc() => new(_f, _c.TenantId!.Value, _c.UserId);

    public async Task<IActionResult> Index()
    {
        await using var db = _f.Create(_c.TenantId!.Value, _c.UserId);
        ViewBag.Customers = await db.Parties.AsNoTracking().Where(p => p.Kind == "Customer").OrderBy(p => p.Code).ToListAsync();
        var invoices = await db.SalesInvoices.AsNoTracking().OrderByDescending(i => i.Number).Take(50).ToListAsync();
        ViewBag.Names = ((List<Party>)ViewBag.Customers).ToDictionary(p => p.Id, p => p.Code + " " + p.Name);
        ViewBag.Projects = await db.Projects.AsNoTracking().Where(p => p.Status == "Open").OrderBy(p => p.Code).ToListAsync();
        return View(invoices);
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> AddCustomer(string code, string name, string? taxId)
    {
        try { await new PartyService(_f, _c.TenantId!.Value, _c.UserId).AddAsync("Customer", code, name, string.IsNullOrWhiteSpace(taxId) ? null : taxId.Trim(), 0, 30); }
        catch (Exception ex) when (ex is DomainRuleException || ex is InvalidOperationException) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> Create(Guid customerId, DateOnly date, string[] desc, decimal[] qty, decimal[] price, decimal taxRate, Guid? projectId = null)
    {
        try
        {
            var lines = new List<InvoiceLineInput>();
            for (var i = 0; i < desc.Length; i++)
                if (!string.IsNullOrWhiteSpace(desc[i]) && i < qty.Length && i < price.Length)
                    lines.Add(new InvoiceLineInput(desc[i], qty[i], price[i], 0, taxRate / 100m));
            if (lines.Count == 0) throw new DomainRuleException("Add at least one line.");
            await Svc().CreateDraftAsync(customerId, date, lines, projectId: projectId);
        }
        catch (Exception ex) when (ex is DomainRuleException || ex is InvalidOperationException) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> Submit(Guid id)
    {
        try { await Svc().SubmitAsync(id, _c.UserId!.Value); }
        catch (Exception ex) when (ex is DomainRuleException || ex is InvalidOperationException) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> PostApproved(Guid id)
    {
        try { await Svc().PostApprovedAsync(id); }
        catch (Exception ex) when (ex is DomainRuleException || ex is InvalidOperationException) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }
}
