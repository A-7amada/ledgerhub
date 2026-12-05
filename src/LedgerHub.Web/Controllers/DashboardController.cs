using LedgerHub.Application;
using LedgerHub.Domain.Identity;
using LedgerHub.Infrastructure.Persistence;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;

namespace LedgerHub.Web.Controllers;

/// <summary>LH-073: dashboards by role. A card only appears when the signed-in user holds the permission behind it.</summary>
public class DashboardController : Controller
{
    private readonly TenantDbFactory _f; private readonly ITenantContext _c; private readonly PermissionService _p;
    public DashboardController(TenantDbFactory f, ITenantContext c, PermissionService p) { _f = f; _c = c; _p = p; }

    private static (DateOnly from, DateOnly to) Period(DateOnly? from, DateOnly? to)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var start = from ?? new DateOnly(today.Year, today.Month, 1);
        return (start, to ?? today);
    }

    private DashboardService Svc() => new(_f, _c.TenantId!.Value, _c.UserId);

    public async Task<IActionResult> Index(DateOnly? from, DateOnly? to)
    {
        var (s, e) = Period(from, to);
        var t = _c.TenantId!.Value; var u = _c.UserId!.Value;
        var svc = Svc();
        var money = await _p.CheckAsync(t, u, Permissions.FinanceView) ? await svc.MoneyAsync(s, e) : null;
        var people = await _p.CheckAsync(t, u, Permissions.HrView) ? await svc.PeopleAsync() : null;
        return View(new DashboardCards(money, people, s, e));
    }

    [RequirePermission(Permissions.FinanceView)]
    public async Task<IActionResult> Finance(DateOnly? from, DateOnly? to)
    {
        var (s, e) = Period(from, to);
        return View("Index", new DashboardCards(await Svc().MoneyAsync(s, e), null, s, e));
    }

    [RequirePermission(Permissions.HrView)]
    public async Task<IActionResult> People()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return View("Index", new DashboardCards(null, await Svc().PeopleAsync(), today, today));
    }
}
