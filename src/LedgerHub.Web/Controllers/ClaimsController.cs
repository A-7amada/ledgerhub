using LedgerHub.Application;
using LedgerHub.Domain.Identity;
using LedgerHub.Infrastructure.Persistence;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;

namespace LedgerHub.Web.Controllers;

/// <summary>LH-103: employee expense claims with receipts, the approval step and the reconciliation view.</summary>
[RequirePermission(Permissions.FinanceView)]
public class ClaimsController : Controller
{
    private readonly TenantDbFactory _f; private readonly ITenantContext _c; private readonly IStringLocalizer<SharedResource> _l;
    public ClaimsController(TenantDbFactory f, ITenantContext c, IStringLocalizer<SharedResource> l) { _f = f; _c = c; _l = l; }
    private ExpenseClaimService Svc() => new(_f, _c.TenantId!.Value, _c.UserId);

    public async Task<IActionResult> Index()
    {
        await using var db = _f.Create(_c.TenantId!.Value, _c.UserId);
        ViewBag.Employees = await db.Employees.AsNoTracking().Where(e => e.TerminationDate == null).OrderBy(e => e.Code).ToListAsync();
        ViewBag.Accounts = await db.Accounts.AsNoTracking().Where(a => a.IsPosting && a.IsActive && a.Type == "Expense").OrderBy(a => a.Code).ToListAsync();
        return View(await Svc().ListAsync());
    }

    public async Task<IActionResult> Reconcile() => View(await Svc().ReconcileAsync());

    private async Task<IActionResult> Run(Func<Task> act)
    {
        try { await act(); }
        catch (Exception ex) when (ex is Domain.Master.DomainRuleException || ex is InvalidOperationException || ex is DbUpdateException)
        { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> Create(Guid employeeId, DateOnly claimDate, string desc1, string account1, decimal amount1,
        string? desc2, string? account2, decimal? amount2, IFormFile? receipt)
    {
        try
        {
            var lines = new List<ClaimLineInput> { new(desc1, account1, amount1) };
            if (!string.IsNullOrWhiteSpace(desc2) && !string.IsNullOrWhiteSpace(account2) && amount2 is > 0)
                lines.Add(new ClaimLineInput(desc2, account2, amount2.Value));
            if (receipt != null && receipt.Length > 0)
            {
                using var ms = new MemoryStream();
                await receipt.CopyToAsync(ms);
                lines[0] = lines[0] with { ReceiptName = Path.GetFileName(receipt.FileName), ReceiptContentType = receipt.ContentType, ReceiptBytes = ms.ToArray() };
            }
            var claim = await Svc().CreateDraftAsync(employeeId, claimDate, null, lines);
            await Svc().SubmitAsync(claim.Id, _c.UserId!.Value);
        }
        catch (Exception ex) when (ex is Domain.Master.DomainRuleException || ex is InvalidOperationException || ex is DbUpdateException)
        { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public Task<IActionResult> Approve(Guid id) => Run(async () => await Svc().ApproveAsync(id, _c.UserId!.Value, DateOnly.FromDateTime(DateTime.UtcNow)));

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public Task<IActionResult> Reject(Guid id, string reason) => Run(async () => await Svc().RejectAsync(id, _c.UserId!.Value, reason));
}
