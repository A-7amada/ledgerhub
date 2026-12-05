using LedgerHub.Application;
using LedgerHub.Domain.Identity;
using LedgerHub.Infrastructure.Persistence;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Web.Controllers;

/// <summary>LH-096: projects (job orders).</summary>
[RequirePermission(Permissions.FinanceView)]
public class ProjectsController : Controller
{
    private readonly TenantDbFactory _f; private readonly ITenantContext _c;
    public ProjectsController(TenantDbFactory f, ITenantContext c) { _f = f; _c = c; }
    private ProjectService Svc() => new(_f, _c.TenantId!.Value, _c.UserId);

    public async Task<IActionResult> Index()
    {
        await using var db = _f.Create(_c.TenantId!.Value, _c.UserId);
        ViewBag.Customers = await db.Parties.AsNoTracking().Where(p => p.Kind == "Customer").OrderBy(p => p.Code).ToListAsync();
        ViewBag.CostCentres = await db.CostCentres.AsNoTracking().Where(c => c.IsActive).OrderBy(c => c.Code).ToListAsync();
        ViewBag.Names = await db.Parties.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Name);
        return View(await Svc().ListAsync());
    }

    private async Task<IActionResult> Run(Func<Task> act)
    {
        try { await act(); }
        catch (Exception ex) when (ex is Domain.Master.DomainRuleException || ex is InvalidOperationException || ex is DbUpdateException)
        { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public Task<IActionResult> Create(string code, string name, Guid? customerId, Guid? costCentreId, DateOnly? startDate, DateOnly? endDate)
        => Run(() => Svc().AddAsync(code, name, customerId, costCentreId, startDate, endDate));

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public Task<IActionResult> Close(Guid id) => Run(() => Svc().CloseAsync(id));

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public Task<IActionResult> Reopen(Guid id) => Run(() => Svc().ReopenAsync(id));

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public Task<IActionResult> Delete(Guid id) => Run(() => Svc().DeleteAsync(id));
}
