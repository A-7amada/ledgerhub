using LedgerHub.Application;
using LedgerHub.Domain.Identity;
using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Persistence;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;

namespace LedgerHub.Web.Controllers;

/// <summary>LH-145: the users and roles screen.</summary>
[RequirePermission(Permissions.UsersManage)]
public class UsersController : Controller
{
    private readonly TenantDbFactory _f; private readonly ITenantContext _c; private readonly IStringLocalizer<SharedResource> _l;
    public UsersController(TenantDbFactory f, ITenantContext c, IStringLocalizer<SharedResource> l) { _f = f; _c = c; _l = l; }
    private UserAdministrationService Svc() => new(_f, _c.TenantId!.Value, _c.UserId);

    public async Task<IActionResult> Index()
    {
        ViewBag.Roles = await Svc().RolesAsync();
        return View(await Svc().ListAsync());
    }

    private async Task<IActionResult> Run(Func<Task> act)
    {
        try { await act(); }
        catch (Exception ex) when (ex is DomainRuleException || ex is InvalidOperationException || ex is DbUpdateException)
        { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public Task<IActionResult> Add(string userName, string email, Guid roleId, string password) =>
        Run(async () => await Svc().AddAsync(userName, email, roleId, password));

    [HttpPost]
    public Task<IActionResult> SetRole(Guid id, Guid roleId) => Run(async () => await Svc().SetRoleAsync(id, roleId));

    [HttpPost]
    public Task<IActionResult> Deactivate(Guid id) => Run(async () => await Svc().SetActiveAsync(id, false));

    [HttpPost]
    public Task<IActionResult> Activate(Guid id) => Run(async () => await Svc().SetActiveAsync(id, true));

    [HttpPost]
    public Task<IActionResult> Reset(Guid id, string password) => Run(async () => await Svc().ResetPasswordAsync(id, password));
}
