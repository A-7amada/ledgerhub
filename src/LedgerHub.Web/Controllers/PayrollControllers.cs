using LedgerHub.Application;
using LedgerHub.Domain.Platform;
using LedgerHub.Domain.Identity;
using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Persistence;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Web.Controllers;

/// <summary>UI slice 2: employees and payroll. Payroll rates are experimental, not legally certified.</summary>
[RequirePermission(Permissions.FinanceView)]
[RequireFeature(PlanFeatures.People)]
public class EmployeesController : Controller
{
    private readonly TenantDbFactory _f; private readonly ITenantContext _c;
    public EmployeesController(TenantDbFactory f, ITenantContext c) { _f = f; _c = c; }

    public async Task<IActionResult> Index()
    {
        await using var db = _f.Create(_c.TenantId!.Value, _c.UserId);
        ViewBag.Users = await db.Users.AsNoTracking().OrderBy(u => u.UserName).ToListAsync();
        return View(await db.Employees.AsNoTracking().OrderBy(e => e.Code).ToListAsync());
    }

    /// <summary>LH-070: link the worker's sign-in to their employee record so the portal can scope what they see.</summary>
    [HttpPost, RequirePermission(Permissions.UsersManage)]
    public async Task<IActionResult> LinkUser(Guid employeeId, Guid userId)
    {
        await using var db = _f.Create(_c.TenantId!.Value, _c.UserId);
        var e = await db.Employees.FirstOrDefaultAsync(x => x.Id == employeeId);
        if (e == null) return NotFound();
        var taken = await db.Employees.AnyAsync(x => x.UserId == userId && x.Id != employeeId);
        if (taken) TempData["Error"] = "That sign-in is already linked to another employee.";
        else
        {
            e.UserId = userId;
            db.AuditEntries.Add(new LedgerHub.Domain.Audit.AuditEntry { TenantId = _c.TenantId!.Value, UserId = _c.UserId, Action = "employee.link", Entity = "Employee", EntityId = e.Id.ToString(), After = System.Text.Json.JsonSerializer.Serialize(new { userId }) });
            await db.SaveChangesAsync();
            TempData["Linked"] = e.Code;
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> Add(string code, string nameEn, string nameAr, decimal basic, DateOnly hire)
    {
        try
        {
            var svc = new EmployeeService(_f, _c.TenantId!.Value, FieldCrypto.FromEnvironment(), _c.UserId);
            await svc.AddAsync(code, string.IsNullOrWhiteSpace(nameAr) ? nameEn : nameAr, nameEn, null, null, hire, basic);
        }
        catch (Exception ex) when (ex is DomainRuleException || ex is InvalidOperationException) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }
}

[RequirePermission(Permissions.FinanceView)]
[RequireFeature(PlanFeatures.People)]
public class PayrollController : Controller
{
    private readonly TenantDbFactory _f; private readonly ITenantContext _c;
    public PayrollController(TenantDbFactory f, ITenantContext c) { _f = f; _c = c; }
    private PayrollService Svc() => new(_f, _c.TenantId!.Value, _c.UserId);

    public async Task<IActionResult> Index()
    {
        await using var db = _f.Create(_c.TenantId!.Value, _c.UserId);
        var runs = await db.PayrollRuns.AsNoTracking().OrderByDescending(r => r.Year).ThenByDescending(r => r.Month).ToListAsync();
        var totals = await db.PayrollLines.AsNoTracking().GroupBy(l => l.RunId).Select(g => new { g.Key, Gross = g.Sum(x => x.Gross), Net = g.Sum(x => x.Net), N = g.Count() }).ToListAsync();
        ViewData["Totals"] = totals.ToDictionary(t => t.Key, t => (t.N, t.Gross, t.Net));
        return View(runs);
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> Prepare(int year, int month)
    {
        try { await Svc().PrepareAsync(year, month, _c.UserId!.Value); }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> Approve(Guid id)
    {
        try { await Svc().ApproveAsync(id, _c.UserId!.Value); }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> Post(Guid id)
    {
        try { await Svc().PostToLedgerAsync(id); }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> Labour(int? year, Guid? projectId)
    {
        var y = year ?? DateTime.UtcNow.Year;
        await using (var db = _f.Create(_c.TenantId!.Value, _c.UserId))
        {
            ViewBag.Projects = await db.Projects.AsNoTracking().OrderBy(p => p.Code).ToListAsync();
        }
        ViewBag.Year = y; ViewBag.ProjectId = projectId;
        return View(await new LabourCostService(_f, _c.TenantId!.Value, _c.UserId).ReportAsync(y, 1, y, 12, null, projectId));
    }
}
