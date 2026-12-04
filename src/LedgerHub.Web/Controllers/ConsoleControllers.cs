using Microsoft.EntityFrameworkCore;
using LedgerHub.Application;
using LedgerHub.Domain.Identity;
using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Persistence;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;

namespace LedgerHub.Web.Controllers;

/// <summary>First UI slice: reports, jobs and approvals. Tenant and user come from the cookie only.</summary>
[RequirePermission(Permissions.FinanceView)]
public class FinanceController : Controller
{
    private readonly TenantDbFactory _f; private readonly ITenantContext _c;
    public FinanceController(TenantDbFactory f, ITenantContext c) { _f = f; _c = c; }

    public async Task<IActionResult> TrialBalance(DateOnly? from, DateOnly? to)
    {
        var end = to ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var start = from ?? new DateOnly(end.Year, 1, 1);
        var rows = await new ReportService(_f, _c.TenantId!.Value, _c.UserId).TrialBalanceAsync(start, end);
        ViewBag.From = start; ViewBag.To = end;
        return View(rows);
    }

    /// <summary>LH-031/LH-141: closing a period shuts the month for posting and tells PeopleHub through the outbox.</summary>
    [HttpPost, RequirePermission(Permissions.SettingsManage)]
    public async Task<IActionResult> ClosePeriod(int year, int month)
    {
        if (year is < 2000 or > 2100 || month is < 1 or > 12) return RedirectToAction(nameof(TrialBalance));
        await new LedgerService(_f, _c.TenantId!.Value, _c.UserId).ClosePeriodAsync(year, month);
        TempData["Closed"] = $"{year}-{month:00}";
        return RedirectToAction(nameof(TrialBalance));
    }

    public async Task<IActionResult> Journals()
    {
        await using var db = _f.Create(_c.TenantId!.Value, _c.UserId);
        ViewBag.Accounts = await db.Accounts.AsNoTracking().Where(a => a.IsPosting && a.IsActive).OrderBy(a => a.Code).Select(a => a.Code + " " + a.NameEn).ToListAsync();
        return View(await db.Journals.AsNoTracking().OrderByDescending(j => j.Number).Take(50).ToListAsync());
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> PostJournal(DateOnly date, string description, string[] code, decimal[] debit, decimal[] credit)
    {
        try
        {
            var lines = new List<PostingLine>();
            for (var i = 0; i < code.Length; i++)
                if (!string.IsNullOrWhiteSpace(code[i]))
                    lines.Add(new PostingLine(code[i].Trim().Split(' ')[0], i < debit.Length ? debit[i] : 0, i < credit.Length ? credit[i] : 0));
            var j = await new LedgerService(_f, _c.TenantId!.Value, _c.UserId).PostAsync(date, description ?? "", lines, "Manual");
            TempData["Ok"] = j.Number.ToString();
        }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Journals));
    }

    /// <summary>LH-063 returns and credit notes: a sales return takes goods back against a posted invoice, a purchase return sends them back against a supplier bill.</summary>
    public async Task<IActionResult> Returns()
    {
        await using var db = _f.Create(_c.TenantId!.Value, _c.UserId);
        ViewBag.Invoices = await db.SalesInvoices.AsNoTracking().Where(i => i.Status == "Posted").OrderByDescending(i => i.Number).Take(50).ToListAsync();
        ViewBag.Bills = await db.SupplierBills.AsNoTracking().OrderByDescending(b => b.Date).Take(50).ToListAsync();
        ViewBag.Items = await db.Items.AsNoTracking().OrderBy(i => i.Code).Take(200).ToListAsync();
        ViewBag.Warehouses = await db.Warehouses.AsNoTracking().OrderBy(w => w.Code).ToListAsync();
        ViewBag.Names = await db.SalesInvoices.AsNoTracking().Select(i => new { i.Id, i.Number }).ToDictionaryAsync(x => x.Id, x => x.Number);
        ViewBag.BillNames = await db.SupplierBills.AsNoTracking().Select(b => new { b.Id, b.SupplierInvoiceNo }).ToDictionaryAsync(x => x.Id, x => x.SupplierInvoiceNo);
        return View(await db.ReturnDocuments.AsNoTracking().OrderByDescending(r => r.CreatedUtc).Take(50).ToListAsync());
    }

    /// <summary>The form takes a VAT percentage (14), the service takes a rate (0.14).</summary>
    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> SalesReturn(Guid documentId, DateOnly date, string? reason, Guid? itemId, Guid? warehouseId, decimal qty, decimal unitPrice, decimal taxRate)
    {
        try
        {
            var doc = await new ReturnService(_f, _c.TenantId!.Value, _c.UserId)
                .SalesReturnAsync(documentId, date, reason ?? "", new[] { new ReturnService.Line(itemId, warehouseId, qty, unitPrice, taxRate / 100m) });
            TempData["Ok"] = doc.Number;
        }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Returns));
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> PurchaseReturn(Guid documentId, DateOnly date, string? reason, Guid? itemId, Guid? warehouseId, decimal qty, decimal unitPrice, decimal taxRate)
    {
        try
        {
            var doc = await new ReturnService(_f, _c.TenantId!.Value, _c.UserId)
                .PurchaseReturnAsync(documentId, date, reason ?? "", new[] { new ReturnService.Line(itemId, warehouseId, qty, unitPrice, taxRate / 100m) });
            TempData["Ok"] = doc.Number;
        }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Returns));
    }

    public async Task<IActionResult> TrialBalanceCsv(DateOnly from, DateOnly to)
    {
        var rows = await new ReportService(_f, _c.TenantId!.Value, _c.UserId).TrialBalanceAsync(from, to);
        return File(System.Text.Encoding.UTF8.GetBytes(ReportService.ToCsv(rows)), "text/csv", $"trial-balance-{from:yyyyMMdd}-{to:yyyyMMdd}.csv");
    }
}

[RequirePermission(Permissions.UsersManage)]
public class JobsController : Controller
{
    private readonly TenantDbFactory _f; private readonly ITenantContext _c;
    public JobsController(TenantDbFactory f, ITenantContext c) { _f = f; _c = c; }
    public async Task<IActionResult> Index() => View(await new JobQueue(_f, _c.TenantId!.Value).DeadLettersAsync());
}

[RequirePermission(Permissions.FinanceView)]
public class ApprovalsController : Controller
{
    private readonly TenantDbFactory _f; private readonly ITenantContext _c;
    public ApprovalsController(TenantDbFactory f, ITenantContext c) { _f = f; _c = c; }
    private ApprovalService Svc() => new(_f, _c.TenantId!.Value, _c.UserId);

    public async Task<IActionResult> Index() => View(await Svc().InboxAsync(_c.UserId!.Value));

    [HttpPost]
    public async Task<IActionResult> Approve(Guid id)
    {
        try { await Svc().ApproveAsync(id, _c.UserId!.Value, new SodService(_f, _c.TenantId!.Value, _c.UserId)); }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    public async Task<IActionResult> Reject(Guid id, string reason)
    {
        try { await Svc().RejectAsync(id, _c.UserId!.Value, reason); }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }
}

[RequirePermission(Permissions.AuditView)]
public class AuditController : Controller
{
    private readonly TenantDbFactory _f; private readonly ITenantContext _c;
    public AuditController(TenantDbFactory f, ITenantContext c) { _f = f; _c = c; }
    public async Task<IActionResult> Index(string? kind)
    {
        await using var db = _f.Create(_c.TenantId!.Value, _c.UserId);
        var q = db.AuditEntries.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(kind)) q = q.Where(a => a.Action == kind);
        ViewData["Kind"] = kind;
        return View(await q.OrderByDescending(a => a.AtUtc).Take(200).ToListAsync());
    }
}
