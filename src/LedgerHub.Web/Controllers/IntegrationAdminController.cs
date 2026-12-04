using LedgerHub.Application;
using LedgerHub.Domain.Identity;
using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;

namespace LedgerHub.Web.Controllers;

/// <summary>Integration admin (LH-136): link status, pairing code, key rotation. One-time secrets are shown once and never stored in plain text.</summary>
[RequirePermission(Permissions.UsersManage)]
public class IntegrationController : Controller
{
    private readonly IntegrationService _svc; private readonly ITenantContext _c;
    public IntegrationController(IntegrationService svc, ITenantContext c) { _svc = svc; _c = c; }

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
}
