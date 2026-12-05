using LedgerHub.Application;
using LedgerHub.Domain.Identity;
using LedgerHub.Infrastructure.Persistence;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;

namespace LedgerHub.Web.Controllers;

/// <summary>LH-101: monthly budgets per cost centre and the budget against actual report.</summary>
[RequirePermission(Permissions.FinanceView)]
public class BudgetsController : Controller
{
    private readonly TenantDbFactory _f; private readonly ITenantContext _c; private readonly IStringLocalizer<SharedResource> _l;
    public BudgetsController(TenantDbFactory f, ITenantContext c, IStringLocalizer<SharedResource> l) { _f = f; _c = c; _l = l; }
    private BudgetService Svc() => new(_f, _c.TenantId!.Value, _c.UserId);

    public async Task<IActionResult> Index(int? year)
    {
        var y = year ?? DateTime.UtcNow.Year;
        var svc = Svc();
        ViewBag.Year = y;
        await using var db = _f.Create(_c.TenantId!.Value, _c.UserId);
        ViewBag.CostCentres = await db.CostCentres.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.Code).ToListAsync();
        ViewBag.Month = DateTime.UtcNow.Month;
        return View(await svc.ReportAsync(y));
    }

    private async Task<IActionResult> Run(Func<Task> act, int year)
    {
        try { await act(); TempData["Info"] = _l["FbSaved"].Value; }
        catch (Exception ex) when (ex is Domain.Master.DomainRuleException || ex is InvalidOperationException || ex is DbUpdateException)
        { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index), new { year });
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public Task<IActionResult> Set(Guid costCentreId, int year, int month, decimal amount)
        => Run(() => Svc().SetAsync(costCentreId, year, month, amount), year);

    /// <summary>Cost centres had no screen of their own; a budget needs one, so it can be created here.</summary>
    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public Task<IActionResult> AddCostCentre(string code, string nameAr, string nameEn, int year)
        => Run(() => new OrganizationService(_f, _c.TenantId!.Value, _c.UserId).AddCostCentreAsync(code, nameAr, nameEn), year);

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public Task<IActionResult> Threshold(int year, int warnPercent, bool blocking)
        => Run(async () => { await Svc().SetWarnPercentAsync(warnPercent); await Svc().SetBlockingAsync(blocking); }, year);
}
