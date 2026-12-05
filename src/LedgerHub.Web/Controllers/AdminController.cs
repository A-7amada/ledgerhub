using LedgerHub.Application;
using LedgerHub.Domain.Identity;
using LedgerHub.Infrastructure.Persistence;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;

namespace LedgerHub.Web.Controllers;

[RequirePermission(Permissions.UsersManage)]
public class AdminController : Controller
{
    private readonly TenantDbFactory _f; private readonly ITenantContext _c;
    public AdminController(TenantDbFactory f, ITenantContext c) { _f = f; _c = c; }

    public IActionResult Ping() => Ok(new { ok = true });

    /// <summary>LH-080: what this company's plan turns on.</summary>
    public async Task<IActionResult> Index()
    {
        var svc = new EntitlementService(_f, _c.TenantId!.Value, _c.UserId);
        ViewBag.Plan = await svc.PlanAsync();
        ViewBag.Features = await svc.FeaturesAsync();
        return View();
    }
}
