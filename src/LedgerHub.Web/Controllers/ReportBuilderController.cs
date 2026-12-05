using LedgerHub.Application;
using LedgerHub.Domain.Identity;
using LedgerHub.Infrastructure.Persistence;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;

namespace LedgerHub.Web.Controllers;

/// <summary>LH-074: save a report filter, run it now, download the file, and let the schedule run it.</summary>
[RequirePermission(Permissions.FinanceView)]
public class ReportsController : Controller
{
    private readonly TenantDbFactory _f; private readonly ITenantContext _c; private readonly IStringLocalizer<SharedResource> _l;
    public ReportsController(TenantDbFactory f, ITenantContext c, IStringLocalizer<SharedResource> l) { _f = f; _c = c; _l = l; }
    private ReportBuilderService Svc() => new(_f, _c.TenantId!.Value, _c.UserId);

    public async Task<IActionResult> Index()
    {
        await using var db = _f.Create(_c.TenantId!.Value, _c.UserId);
        ViewBag.CostCentres = await db.CostCentres.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.Code).ToListAsync();
        ViewBag.Runs = await db.SavedReportRuns.AsNoTracking().OrderByDescending(r => r.RunUtc).Take(20).ToListAsync();
        return View(await Svc().ListAsync());
    }

    [HttpPost]
    public async Task<IActionResult> Save(string name, string reportKey, DateOnly from, DateOnly to, Guid? costCentreId,
        string groupBy, string schedule, string? recipients)
    {
        try
        {
            await Svc().SaveAsync(name, reportKey, from, to, costCentreId, groupBy, schedule, recipients, User.Identity?.Name ?? "user");
            TempData["Info"] = _l["FbSaved"].Value;
        }
        catch (Exception ex) when (ex is Domain.Master.DomainRuleException || ex is InvalidOperationException)
        { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Run(Guid id)
    {
        try
        {
            var run = await Svc().RunAsync(id);
            TempData["Info"] = run is null ? _l["RbSkipped"].Value : string.Format(_l["RbRan"].Value, run.RowCount);
        }
        catch (Exception ex) when (ex is Domain.Master.DomainRuleException || ex is InvalidOperationException)
        { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }


    /// <summary>LH-075: labour cost against revenue, by project and by cost centre.</summary>
    public async Task<IActionResult> Labour(int? year)
    {
        var y = year ?? DateTime.UtcNow.Year;
        ViewBag.Year = y;
        var svc = new LabourRevenueService(_f, _c.TenantId!.Value, _c.UserId);
        var from = new DateOnly(y, 1, 1); var to = new DateOnly(y, 12, 31);
        ViewBag.ByCostCentre = await svc.ByCostCentreAsync(from, to);
        return View(await svc.ByProjectAsync(from, to));
    }

    public async Task<IActionResult> LabourCsv(int? year)
    {
        var y = year ?? DateTime.UtcNow.Year;
        var rows = await new LabourRevenueService(_f, _c.TenantId!.Value, _c.UserId).ByProjectAsync(new DateOnly(y, 1, 1), new DateOnly(y, 12, 31));
        var sb = new System.Text.StringBuilder("Code,Name,Revenue,Labour,Margin,MarginPct\n");
        foreach (var r in rows)
            sb.AppendLine($"{r.Code},{r.Name.Replace(',', ' ')},{r.Revenue:0.00},{r.Labour:0.00},{r.Margin:0.00},{r.MarginPct:0.00}");
        return File(System.Text.Encoding.UTF8.GetBytes(sb.ToString()), "text/csv", $"labour-vs-revenue-{y}.csv");
    }

    public async Task<IActionResult> Download(Guid id, string format = "csv")
    {
        var saved = await Svc().GetAsync(id);
        var (bytes, contentType, fileName) = await Svc().BuildAsync(saved, format);
        return File(bytes, contentType, fileName);
    }
}
