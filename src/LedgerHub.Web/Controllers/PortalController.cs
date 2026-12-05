using LedgerHub.Application;
using LedgerHub.Domain.Platform;
using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Persistence;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Web.Controllers;

/// <summary>
/// LH-070 worker self-service. Any signed-in worker may open it: everything on the page is scoped to the employee
/// record their sign-in is linked to, so there is nothing here to guard with a permission.
/// </summary>
[Authorize]
[RequireFeature(PlanFeatures.People)]
public class PortalController : Controller
{
    private readonly TenantDbFactory _f; private readonly ITenantContext _c;
    public PortalController(TenantDbFactory f, ITenantContext c) { _f = f; _c = c; }
    private PortalService Svc() => new(_f, _c.TenantId!.Value, _c.UserId);

    public async Task<IActionResult> Index()
    {
        var userId = _c.UserId!.Value;
        var portal = Svc();
        try
        {
            var me = await portal.MeAsync(userId);
            ViewBag.Me = me;
            ViewBag.Payslips = await portal.MyPayslipsAsync(userId);
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            ViewBag.Punches = await portal.MyPunchesAsync(userId, today.AddDays(-30), today);
            ViewBag.Leaves = await portal.MyLeavesAsync(userId);
            await using var db = _f.Create(_c.TenantId!.Value, _c.UserId);
            var types = await db.LeaveTypes.AsNoTracking().OrderBy(t => t.Code).ToListAsync();
            ViewBag.Types = types;
            var balances = new Dictionary<Guid, decimal>();
            foreach (var t in types) balances[t.Id] = await portal.MyBalanceAsync(userId, t.Id);
            ViewBag.Balances = balances;
            return View();
        }
        catch (DomainRuleException ex)
        {
            ViewBag.Message = ex.Message;
            return View();
        }
    }

    [HttpPost]
    public async Task<IActionResult> RequestLeave(Guid typeId, DateOnly from, DateOnly to)
    {
        try
        {
            var r = await Svc().RequestLeaveAsync(_c.UserId!.Value, typeId, from, to);
            TempData["Ok"] = r.Status;
        }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }
}
