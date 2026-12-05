using LedgerHub.Application;
using LedgerHub.Domain.Identity;
using LedgerHub.Infrastructure.Persistence;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;

namespace LedgerHub.Web.Controllers;

/// <summary>LH-102: recurring journal templates and the run that posts what is due.</summary>
[RequirePermission(Permissions.FinanceView)]
public class RecurringController : Controller
{
    private readonly TenantDbFactory _f; private readonly ITenantContext _c; private readonly IStringLocalizer<SharedResource> _l;
    public RecurringController(TenantDbFactory f, ITenantContext c, IStringLocalizer<SharedResource> l) { _f = f; _c = c; _l = l; }
    private RecurringJournalService Svc() => new(_f, _c.TenantId!.Value, _c.UserId);

    public async Task<IActionResult> Index()
    {
        await using var db = _f.Create(_c.TenantId!.Value, _c.UserId);
        ViewBag.Accounts = await db.Accounts.AsNoTracking().Where(a => a.IsPosting && a.IsActive).OrderBy(a => a.Code).ToListAsync();
        return View(await Svc().ListAsync());
    }

    private async Task<IActionResult> Run(Func<Task> act)
    {
        try { await act(); }
        catch (Exception ex) when (ex is Domain.Master.DomainRuleException || ex is InvalidOperationException || ex is DbUpdateException)
        { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public Task<IActionResult> Create(string code, string description, int dayOfMonth, DateOnly startDate,
        string debitAccount, string creditAccount, decimal amount)
        => Run(() => Svc().AddAsync(code, description, dayOfMonth, startDate, null, new[]
        {
            new RecurringLineInput(debitAccount, amount, 0), new RecurringLineInput(creditAccount, 0, amount)
        }));

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public Task<IActionResult> Deactivate(Guid id) => Run(() => Svc().DeactivateAsync(id));

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> Generate()
    {
        try
        {
            var r = await Svc().GenerateDueAsync(DateOnly.FromDateTime(DateTime.UtcNow));
            TempData["Info"] = r.Skipped > 0
                ? _l["FrRanSkipped", r.Generated.ToString(), r.SkippedPeriod ?? ""].Value
                : _l["FrRan", r.Generated.ToString()].Value;
        }
        catch (Exception ex) when (ex is Domain.Master.DomainRuleException || ex is InvalidOperationException || ex is DbUpdateException)
        { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }
}
