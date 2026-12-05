using Microsoft.EntityFrameworkCore;
using LedgerHub.Application;
using LedgerHub.Domain.Platform;
using LedgerHub.Domain.Identity;
using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;

namespace LedgerHub.Web.Controllers;

/// <summary>Integration admin (LH-136): link status, pairing code, key rotation. One-time secrets are shown once and never stored in plain text.</summary>
[RequirePermission(Permissions.UsersManage)]
[RequireFeature(PlanFeatures.Integration)]
public class IntegrationController : Controller
{
    private readonly IntegrationService _svc; private readonly ITenantContext _c; private readonly LedgerHub.Infrastructure.Persistence.TenantDbFactory _f;
    public IntegrationController(IntegrationService svc, ITenantContext c, LedgerHub.Infrastructure.Persistence.TenantDbFactory f) { _svc = svc; _c = c; _f = f; }

    public async Task<IActionResult> Index()
    {
        var s = await _svc.StatusAsync(_c.TenantId!.Value);
        return View(s);
    }

    [HttpPost]
    public async Task<IActionResult> PairingCode()
    {
        Response.Headers["Cache-Control"] = "no-store";
        ViewBag.Code = await _svc.CreatePairingCodeAsync(_c.TenantId!.Value);
        return View("Index", await _svc.StatusAsync(_c.TenantId!.Value));
    }

    [HttpPost]
    public async Task<IActionResult> Rotate()
    {
        Response.Headers["Cache-Control"] = "no-store";
        try { ViewBag.Rotated = await _svc.RotateKeyAsync(_c.TenantId!.Value); }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return View("Index", await _svc.StatusAsync(_c.TenantId!.Value));
    }

    [RequirePermission(Permissions.SettingsManage)]
    public async Task<IActionResult> Mapping()
    {
        var svc = new PayrollMappingService(_f, _c.TenantId!.Value, _c.UserId);
        await svc.EnsureDefaultsAsync();
        await using var db = _f.Create(_c.TenantId!.Value, _c.UserId);
        ViewBag.Accounts = await db.Accounts.AsNoTracking().Where(a => a.IsPosting && a.IsActive).OrderBy(a => a.Code).Select(a => a.Code + " " + a.NameEn).ToListAsync();
        return View(await svc.GetAsync());
    }

    /// <summary>LH-142: link health in one place.</summary>
    public async Task<IActionResult> Health()
        => View(await new IntegrationHealthService(_f, _c.TenantId!.Value, _c.UserId).GetAsync());

    /// <summary>LH-139: every payroll run with what PeopleHub declared next to what was posted here.</summary>
    public async Task<IActionResult> Reconciliation()
    {
        var svc = new PayrollReconciliationService(_f, _c.TenantId!.Value, _c.UserId);
        ViewBag.Money = await svc.MoneyEventsAsync();
        return View(await svc.AcksAsync());
    }

    [HttpPost, RequirePermission(Permissions.SettingsManage)]
    public async Task<IActionResult> SetMapping(string component, string account)
    {
        try { await new PayrollMappingService(_f, _c.TenantId!.Value, _c.UserId).SetAsync(component, (account ?? "").Trim().Split(' ')[0]); }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Mapping));
    }
}
