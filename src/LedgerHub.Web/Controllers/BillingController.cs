using LedgerHub.Application;
using LedgerHub.Domain.Identity;
using LedgerHub.Domain.Platform;
using LedgerHub.Infrastructure.Payments;
using LedgerHub.Infrastructure.Persistence;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Web.Controllers;

/// <summary>
/// LH-082: the company's subscription page and the provider callback. The provider is behind an interface;
/// the one shipped here takes no money, it signs the same callback a real provider sends.
/// </summary>
[RequirePermission(Permissions.SettingsManage)]
public class BillingController : Controller
{
    private readonly TenantDbFactory _f; private readonly ITenantContext _c; private readonly IConfiguration _cfg;
    public BillingController(TenantDbFactory f, ITenantContext c, IConfiguration cfg) { _f = f; _c = c; _cfg = cfg; }

    private IPaymentProvider Provider() => new ManualPaymentProvider(_cfg["Billing:WebhookKey"]);

    public async Task<IActionResult> Index()
    {
        var svc = new BillingService(_f, _c.TenantId!.Value, Provider(), _c.UserId);
        await using var db = _f.Create(null, asAppRole: false);
        var plans = await db.Plans.AsNoTracking().OrderBy(p => p.MinEmployees).ToListAsync();
        var prices = new Dictionary<Guid, decimal>();
        foreach (var p in plans) prices[p.Id] = await svc.PriceAsync(p.Code);
        ViewBag.Prices = prices;
        ViewBag.Subscription = await new SubscriptionService(_f).GetAsync(_c.TenantId!.Value);
        ViewBag.Plans = plans;
        ViewBag.Message = TempData["BillingMessage"] as string;
        return View(await svc.InvoicesAsync());
    }

    [HttpPost]
    public async Task<IActionResult> Subscribe(Guid planId)
    {
        try
        {
            var session = await new BillingService(_f, _c.TenantId!.Value, Provider(), _c.UserId).StartAsync(planId);
            return Redirect(session.RedirectUrl);
        }
        catch (LedgerHub.Domain.Master.DomainRuleException ex)
        {
            TempData["BillingMessage"] = ex.Message;
            return RedirectToAction(nameof(Index));
        }
    }

    /// <summary>The provider's own page. It has no money path: it sends the signed callback the provider would send.</summary>
    [HttpGet("/Billing/Checkout/{reference}")]
    public async Task<IActionResult> Checkout(string reference)
    {
        var svc = new BillingService(_f, _c.TenantId!.Value, Provider(), _c.UserId);
        var inv = await svc.InvoiceAsync(reference);
        if (inv == null) return NotFound();
        await using var db = _f.Create(null, asAppRole: false);
        var company = (await db.Tenants.AsNoTracking().FirstAsync(t => t.Id == _c.TenantId!.Value)).ShortName;
        ViewBag.Company = company;
        var manual = (ManualPaymentProvider)Provider();
        var pay = manual.BuildCallback("evt-" + Guid.NewGuid().ToString("N")[..10], PaymentKinds.Succeeded, inv.Reference, inv.Amount);
        var fail = manual.BuildCallback("evt-" + Guid.NewGuid().ToString("N")[..10], PaymentKinds.Failed, inv.Reference, inv.Amount);
        ViewBag.PayBody = pay.Body; ViewBag.PaySignature = pay.Signature;
        ViewBag.FailBody = fail.Body; ViewBag.FailSignature = fail.Signature;
        return View(inv);
    }

    /// <summary>
    /// The checkout page's buttons. This provider has no money path, so it builds the signed callback it would
    /// send and applies it through the same code the webhook uses.
    /// </summary>
    [HttpPost("/Billing/CheckoutPay")]
    public async Task<IActionResult> CheckoutPay(string reference, string outcome)
    {
        var manual = (ManualPaymentProvider)Provider();
        var svc = new BillingService(_f, _c.TenantId!.Value, Provider(), _c.UserId);
        var inv = await svc.InvoiceAsync(reference);
        if (inv == null) return NotFound();
        var kind = outcome == "fail" ? PaymentKinds.Failed : PaymentKinds.Succeeded;
        var (body, sig) = manual.BuildCallback("evt-" + Guid.NewGuid().ToString("N")[..10], kind, inv.Reference, inv.Amount);
        var result = await svc.NotifyAsync(body, sig);
        TempData["BillingMessage"] = result.Outcome;
        return RedirectToAction(nameof(Index));
    }

    /// <summary>What a payment provider calls: signed, and applied once per event id.</summary>
    [AllowAnonymous, HttpPost("/Billing/Webhook"), IgnoreAntiforgeryToken]
    public async Task<IActionResult> Webhook(string company, [FromQuery] string? provider)
    {
        Guid tenantId;
        await using (var db = _f.Create(null, asAppRole: false))
        {
            var t = await db.Tenants.AsNoTracking().FirstOrDefaultAsync(x => x.ShortName == (company ?? "").ToLower());
            if (t == null) return NotFound();
            tenantId = t.Id;
        }
        using var reader = new StreamReader(Request.Body);
        var body = await reader.ReadToEndAsync();
        var signature = Request.Headers["X-LedgerHub-Signature"].ToString();
        var result = await new BillingService(_f, tenantId, Provider()).NotifyAsync(body, signature);
        return result.Outcome switch
        {
            "paid" => Ok(new { status = "paid" }),
            "failed" => Ok(new { status = "failed" }),
            "duplicate" => Ok(new { status = "duplicate", duplicate = true }),
            "bad-signature" => Unauthorized(),
            _ => NotFound(),
        };
    }
}
