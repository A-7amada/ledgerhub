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
        ViewBag.Employees = await db.Employees.AsNoTracking().OrderBy(e => e.Code).ToListAsync();
        var projects = await Svc().ListAsync();
        ViewBag.ProjectNames = projects.ToDictionary(p => p.Id, p => p.Code);
        ViewBag.EmployeeNames = (await db.Employees.AsNoTracking().ToListAsync()).ToDictionary(e => e.Id, e => e.NameEn);
        ViewBag.Assignments = await Svc().AssignmentsAsync();
        return View(projects);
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

    public async Task<IActionResult> Margin(int? year)
    {
        var y = year ?? DateTime.UtcNow.Year;
        ViewBag.Year = y;
        return View(await new ProjectMarginService(_f, _c.TenantId!.Value, _c.UserId).ReportAsync(y, 1, y, 12));
    }

    public async Task<IActionResult> MarginCsv(int? year)
    {
        var y = year ?? DateTime.UtcNow.Year;
        var rows = await new ProjectMarginService(_f, _c.TenantId!.Value, _c.UserId).ReportAsync(y, 1, y, 12);
        var sb = new System.Text.StringBuilder("Code,Name,Revenue,Labour,Stock,Margin,MarginPct\n");
        foreach (var r in rows)
            sb.AppendLine($"{r.Code},{r.Name.Replace(',', ' ')},{r.Revenue:0.00},{r.Labour:0.00},{r.Stock:0.00},{r.Margin:0.00},{r.MarginPct:0.00}");
        return File(System.Text.Encoding.UTF8.GetBytes(sb.ToString()), "text/csv", $"project-margin-{y}.csv");
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public Task<IActionResult> Assign(Guid projectId, Guid employeeId, DateOnly fromDate, DateOnly? toDate, decimal sharePct)
        => Run(() => Svc().AssignAsync(projectId, employeeId, fromDate, toDate, sharePct));

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public Task<IActionResult> Unassign(Guid id) => Run(() => Svc().RemoveAssignmentAsync(id));
}
