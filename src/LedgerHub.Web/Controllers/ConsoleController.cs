using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Persistence;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Web.Controllers;

/// <summary>
/// LH-081: the platform console. Every company with its plan and subscription state, and the buttons that move a
/// company through the lifecycle. Operators are the emails in the platform settings, and every change is audited.
/// </summary>
[RequirePlatformOperator]
public class ConsoleController : Controller
{
    private readonly TenantDbFactory _f;
    public ConsoleController(TenantDbFactory f) => _f = f;

    public async Task<IActionResult> Index()
    {
        var svc = new SubscriptionService(_f);
        await using var db = _f.Create(null, asAppRole: false);
        var tenants = await db.Tenants.AsNoTracking().OrderBy(t => t.CreatedUtc).ToListAsync();
        ViewBag.Plans = await db.Plans.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Code);
        ViewBag.TrialDays = await svc.TrialDaysAsync();
        ViewBag.GraceDays = await svc.GraceDaysAsync();
        ViewBag.RetentionDays = await svc.RetentionDaysAsync();
        ViewBag.Operators = await svc.GetAsync(SubscriptionService.OperatorEmailsKey) ?? "";
        ViewBag.Message = TempData["ConsoleMessage"] as string;
        ViewBag.Sweep = TempData["Sweep"] as string;
        return View(tenants);
    }

    /// <summary>LH-085: what each company used in the period and what it was invoiced and paid.</summary>
    public async Task<IActionResult> Billing(DateTime? from = null, DateTime? to = null)
    {
        var (monthStart, monthEnd) = UsageService.MonthOf(DateTime.UtcNow);
        var start = from ?? monthStart;
        var end = to ?? (from is null ? monthEnd : start.AddMonths(1));
        var rows = await new UsageService(_f).AllAsync(start, end);
        ViewBag.From = start;
        ViewBag.To = end;
        return View(rows);
    }

    private IActionResult Done(string message)
    {
        TempData["ConsoleMessage"] = message;
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> SaveSettings(int trialDays, int graceDays, int retentionDays, string? operators)
    {
        var svc = new SubscriptionService(_f);
        await svc.SetAsync(SubscriptionService.TrialDaysKey, Math.Max(0, trialDays).ToString());
        await svc.SetAsync(SubscriptionService.GraceDaysKey, Math.Max(0, graceDays).ToString());
        await svc.SetAsync(SubscriptionService.RetentionDaysKey, Math.Max(0, retentionDays).ToString());
        await svc.SetAsync(SubscriptionService.OperatorEmailsKey, (operators ?? "").Trim());
        return Done($"Saved: {trialDays} trial days, {graceDays} grace days, {retentionDays} retention days.");
    }

    [HttpPost]
    public async Task<IActionResult> StartTrial(Guid tenantId)
    {
        var s = await new SubscriptionService(_f).StartTrialAsync(tenantId);
        return Done($"Trial started until {s.TrialEndsUtc:yyyy-MM-dd}.");
    }

    [HttpPost]
    public async Task<IActionResult> Activate(Guid tenantId)
    {
        await new SubscriptionService(_f).ActivateAsync(tenantId);
        return Done("Company is active.");
    }

    [HttpPost]
    public async Task<IActionResult> PastDue(Guid tenantId)
    {
        await new SubscriptionService(_f).MarkPastDueAsync(tenantId);
        return Done("Company marked past due.");
    }

    [HttpPost]
    public async Task<IActionResult> Suspend(Guid tenantId, string? reason)
    {
        await new SubscriptionService(_f).SuspendAsync(tenantId,
            string.IsNullOrWhiteSpace(reason) ? "Suspended from the platform console." : reason!);
        return Done("Company suspended: it can read but not write until it is reactivated.");
    }

    /// <summary>LH-151: puts a company on a plan, including one that signed up without it.</summary>
    [HttpPost]
    public async Task<IActionResult> SetPlan(Guid tenantId, Guid planId)
    {
        await using var db = _f.Create(null, asAppRole: false);
        var plan = await db.Plans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == planId);
        if (plan is null) return Done("That plan does not exist.");
        await new SubscriptionService(_f).SetPlanAsync(tenantId, planId);
        return Done($"Plan set to {plan.Code}.");
    }

    [HttpPost]
    public async Task<IActionResult> Archive(Guid tenantId)
    {
        await new SubscriptionService(_f).ArchiveAsync(tenantId);
        return Done("Company archived. Its data stays until the retention window ends.");
    }

    /// <summary>Runs the clock by hand: ended trials go past due, unpaid past due is suspended, retention is reported.</summary>
    [HttpPost]
    public async Task<IActionResult> Sweep()
    {
        var r = await new SubscriptionService(_f).SweepAsync();
        TempData["Sweep"] = $"{r.PastDue} past due, {r.Suspended} suspended, past retention: "
            + (r.PastRetention.Count == 0 ? "none" : string.Join(", ", r.PastRetention));
        return RedirectToAction(nameof(Index));
    }

    /// <summary>LH-090: the load-test seeder, platform operators only.</summary>
    [HttpPost]
    public async Task<IActionResult> SeedInvoices(Guid tenantId, int count)
    {
        try { return Done($"{await new LoadSeedService(_f).SeedInvoicesAsync(tenantId, count)} draft invoices added for load testing."); }
        catch (DomainRuleException ex) { return Done(ex.Message); }
    }
}
