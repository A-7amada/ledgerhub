using LedgerHub.Application;
using LedgerHub.Domain.Identity;
using LedgerHub.Infrastructure.Persistence;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;

namespace LedgerHub.Web.Controllers;

/// <summary>LH-100: the fixed asset register, the monthly depreciation run and disposal.</summary>
[RequirePermission(Permissions.FinanceView)]
public class AssetsController : Controller
{
    private readonly TenantDbFactory _f; private readonly ITenantContext _c; private readonly IStringLocalizer<SharedResource> _l;
    public AssetsController(TenantDbFactory f, ITenantContext c, IStringLocalizer<SharedResource> l) { _f = f; _c = c; _l = l; }
    private FixedAssetService Svc() => new(_f, _c.TenantId!.Value, _c.UserId);

    public async Task<IActionResult> Index()
    {
        var svc = Svc();
        var cats = await svc.CategoriesAsync();
        ViewBag.Categories = cats;
        ViewBag.CategoryNames = cats.ToDictionary(c => c.Id, c => c.Code + " " + c.Name);
        ViewBag.Register = await svc.RegisterAsync();
        var today = DateTime.UtcNow;
        ViewBag.Year = today.Year; ViewBag.Month = today.Month;
        return View(await svc.AssetsAsync());
    }

    public async Task<IActionResult> Register()
    {
        var svc = Svc();
        ViewBag.Categories = await svc.CategoriesAsync();
        return View(await svc.RegisterAsync());
    }

    private async Task<IActionResult> Run(Func<Task> act)
    {
        try { await act(); }
        catch (Exception ex) when (ex is Domain.Master.DomainRuleException || ex is InvalidOperationException || ex is DbUpdateException)
        { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public Task<IActionResult> AddCategory(string code, string name, int lifeMonths, decimal residualPercent)
        => Run(() => Svc().AddCategoryAsync(code, name, lifeMonths, residualPercent));

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public Task<IActionResult> AddAsset(string code, string name, Guid categoryId, decimal cost, DateOnly purchaseDate)
        => Run(() => Svc().AddAssetAsync(code, name, categoryId, cost, purchaseDate));

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> Depreciate(int year, int month)
    {
        try
        {
            var r = await Svc().DepreciateAsync(year, month);
            TempData["Info"] = r.Amount == 0
                ? _l["FaNothing", $"{year}-{month:00}"].Value
                : _l["FaDone", $"{year}-{month:00}", r.Amount.ToString("0.00"), r.Assets.ToString()].Value;
        }
        catch (Exception ex) when (ex is Domain.Master.DomainRuleException || ex is InvalidOperationException || ex is DbUpdateException)
        { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> Dispose(Guid id, DateOnly date, decimal proceeds)
    {
        try { await Svc().DisposeAsync(id, date, proceeds); }
        catch (Exception ex) when (ex is Domain.Master.DomainRuleException || ex is InvalidOperationException || ex is DbUpdateException)
        { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }
}
