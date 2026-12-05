using LedgerHub.Application;
using LedgerHub.Domain.Platform;
using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Persistence;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace LedgerHub.Web.Controllers;

/// <summary>
/// LH-072 WhatsApp bot. Each user links their own number with a one-time code. No WhatsApp provider is
/// configured on the free tier yet, so the page shows the code and lets the user type what they would
/// send on WhatsApp; the bot logic, the confirm step and the audit trail are the real ones.
/// </summary>
[Authorize]
[RequireFeature(PlanFeatures.People)]
public class WhatsAppController : Controller
{
    private readonly TenantDbFactory _f; private readonly ITenantContext _c;
    public WhatsAppController(TenantDbFactory f, ITenantContext c) { _f = f; _c = c; }
    private WhatsAppBotService Svc() => new(_f, _c.TenantId!.Value, _c.UserId);

    public async Task<IActionResult> Index()
    {
        var uid = _c.UserId!.Value;
        var svc = Svc();
        var links = await svc.MyLinksAsync(uid);
        ViewBag.Links = links;
        var number = links.FirstOrDefault(l => l.VerifiedUtc != null)?.Number;
        ViewBag.Number = number;
        ViewBag.Messages = number == null ? Array.Empty<LedgerHub.Domain.Channels.WhatsAppMessage>() : await svc.ConversationAsync(number, 30);
        return View();
    }

    [HttpPost]
    public async Task<IActionResult> Start(string number)
    {
        try
        {
            var code = await Svc().StartLinkAsync(_c.UserId!.Value, number);
            TempData["Code"] = code;
        }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Verify(string number, string code)
    {
        try
        {
            await Svc().VerifyAsync(_c.UserId!.Value, number, code);
            TempData["Ok"] = "verified";
        }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    /// <summary>Provider not connected: this stands in for the message the user would send on WhatsApp.</summary>
    [HttpPost]
    public async Task<IActionResult> Simulate(string text)
    {
        var uid = _c.UserId!.Value;
        var svc = Svc();
        var number = (await svc.MyLinksAsync(uid)).FirstOrDefault(l => l.VerifiedUtc != null)?.Number;
        if (number == null) TempData["Error"] = "Link and verify a number first.";
        else await svc.HandleAsync(number, text ?? "");
        return RedirectToAction(nameof(Index));
    }
}
