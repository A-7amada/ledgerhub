using LedgerHub.Application;
using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Persistence;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LedgerHub.Web.Controllers;

/// <summary>
/// LH-071 notifications centre. Every signed-in user reads their own notifications and sets their own
/// channel preferences, so the page is guarded by sign-in rather than by a permission.
/// </summary>
[Authorize]
public class NotificationsController : Controller
{
    private readonly TenantDbFactory _f; private readonly ITenantContext _c;
    public NotificationsController(TenantDbFactory f, ITenantContext c) { _f = f; _c = c; }
    private NotificationService Svc() => new(_f, _c.TenantId!.Value, _c.UserId);

    public async Task<IActionResult> Index()
    {
        var uid = _c.UserId!.Value;
        var svc = Svc();
        ViewBag.Pref = await svc.PrefAsync(uid);
        ViewBag.Mine = await svc.MineAsync(uid);
        ViewBag.Deliveries = await svc.MyDeliveriesAsync(uid);
        ViewBag.Unread = await svc.UnreadCountAsync(uid);
        return View();
    }

    [HttpPost]
    public async Task<IActionResult> Prefs(bool email, bool whatsapp, string? number, string lang)
    {
        try
        {
            await Svc().SavePrefAsync(_c.UserId!.Value, email, whatsapp, number, lang);
            TempData["Ok"] = "saved";
        }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Sends the signed-in user one test message so they can see their channels at work.</summary>
    [HttpPost]
    public async Task<IActionResult> Test()
    {
        await Svc().NotifyAsync(_c.UserId!.Value, "test.message", "/Notifications");
        TempData["Ok"] = "test";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Read(Guid id)
    {
        try { await Svc().MarkReadAsync(_c.UserId!.Value, id); }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> ReadAll()
    {
        var n = await Svc().MarkAllReadAsync(_c.UserId!.Value);
        TempData["Ok"] = n.ToString();
        return RedirectToAction(nameof(Index));
    }
}
