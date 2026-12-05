using LedgerHub.Application;
using LedgerHub.Domain.Identity;
using LedgerHub.Domain.Master;
using LedgerHub.Domain.Platform;
using LedgerHub.Infrastructure.Persistence;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;

namespace LedgerHub.Web.Controllers;

/// <summary>
/// LH-084: data import with a dry run and a rollback window. A preview writes nothing, a commit writes one
/// batch, and the batch can be rolled back until its window closes.
/// </summary>
[RequirePermission(Permissions.SettingsManage)]
public class ImportController : Controller
{
    private readonly ITenantContext _c;
    private readonly TenantDbFactory _f;

    public ImportController(ITenantContext c, TenantDbFactory f) { _c = c; _f = f; }

    private ImportService Svc() => new(_f, _c.TenantId!.Value, _c.UserId);

    private async Task LoadAsync()
    {
        ViewBag.Batches = await Svc().BatchesAsync();
        ViewBag.Kinds = ImportService.Kinds;
    }

    public async Task<IActionResult> Index()
    {
        await LoadAsync();
        return View();
    }

    /// <summary>Dry run: the whole file is validated and reported, nothing is written.</summary>
    [HttpPost]
    public async Task<IActionResult> Preview(string kind, string csv, string? openingDate)
    {
        try
        {
            ViewBag.Preview = await Svc().PreviewAsync(kind ?? "", csv ?? "");
            ViewBag.Kind = kind;
            ViewBag.Csv = csv;
            ViewBag.OpeningDate = openingDate;
        }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        await LoadAsync();
        return View(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Commit(string kind, string csv, string? openingDate)
    {
        try
        {
            var date = DateOnly.TryParse(openingDate ?? "", out var parsed) ? parsed : (DateOnly?)null;
            await Svc().CommitAsync(kind ?? "", csv ?? "", date);
            TempData["Ok"] = "ImportCommitted";
        }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Rollback(Guid batchId)
    {
        try
        {
            await Svc().RollbackAsync(batchId);
            TempData["Ok"] = "ImportRolledBack";
        }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }
}
