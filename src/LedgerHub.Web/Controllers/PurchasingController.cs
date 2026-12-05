using LedgerHub.Application;
using LedgerHub.Domain.Identity;
using LedgerHub.Infrastructure.Persistence;
using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Web.Controllers;

/// <summary>LH-061 purchasing screen: request, order, receipt and the matched supplier bill.</summary>
[RequirePermission(Permissions.FinanceView)]
public class PurchasingController : Controller
{
    private readonly TenantDbFactory _f; private readonly ITenantContext _c;
    public PurchasingController(TenantDbFactory f, ITenantContext c) { _f = f; _c = c; }
    private PurchasingService Svc() => new(_f, _c.TenantId!.Value, _c.UserId);

    public async Task<IActionResult> Index()
    {
        await using var db = _f.Create(_c.TenantId!.Value, _c.UserId);
        ViewBag.Suppliers = await db.Parties.AsNoTracking().Where(p => p.Kind == "Supplier").OrderBy(p => p.Code).Take(100).ToListAsync();
        ViewBag.Items = await db.Items.AsNoTracking().OrderBy(i => i.Code).Take(100).ToListAsync();
        ViewBag.Warehouses = await db.Warehouses.AsNoTracking().OrderBy(w => w.Code).ToListAsync();
        ViewBag.Names = await db.Parties.AsNoTracking().Select(p => new { p.Id, p.Name, p.Code }).ToDictionaryAsync(x => x.Id, x => x.Code + " " + x.Name);
        ViewBag.Requests = await db.PurchaseRequests.AsNoTracking().OrderByDescending(r => r.Number).Take(25).ToListAsync();
        ViewBag.Orders = await db.PurchaseOrders.AsNoTracking().OrderByDescending(o => o.Number).Take(25).ToListAsync();
        ViewBag.Tolerance = await Svc().ReceiptTolerancePctAsync();
        ViewBag.MatchTolerance = await Svc().MatchToleranceAsync();
        return View();
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> AddSupplier(string code, string name, string? taxId)
    {
        try
        {
            var p = await new PartyService(_f, _c.TenantId!.Value, _c.UserId).AddAsync("Supplier", code, name, taxId, 0, 30);
            TempData["Ok"] = p.Party.Code + " " + p.Party.Name;
        }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> CreateRequest(DateOnly date, Guid? itemId, Guid? warehouseId, string? description, decimal qty, decimal unitPrice, decimal taxPct)
    {
        try
        {
            var r = await Svc().CreateRequestAsync(date,
                new[] { new PurchaseLine(itemId, warehouseId, string.IsNullOrWhiteSpace(description) ? "Item" : description!, qty, unitPrice, taxPct / 100m) });
            TempData["Ok"] = r.Number;
        }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> SubmitRequest(Guid id)
    {
        try { var r = await Svc().SubmitRequestAsync(id, _c.UserId!.Value); TempData["Ok"] = r.Status; }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> PostApprovedRequest(Guid id)
    {
        try { var r = await Svc().PostApprovedRequestAsync(id); TempData["Ok"] = r.Status; }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> MakeOrder(Guid id, Guid supplierId)
    {
        try { var o = await Svc().OrderFromRequestAsync(id, supplierId); TempData["Ok"] = o.Number; }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> Order(Guid id)
    {
        await using var db = _f.Create(_c.TenantId!.Value, _c.UserId);
        var o = await db.PurchaseOrders.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (o == null) return NotFound();
        ViewBag.Lines = await db.PurchaseOrderLines.AsNoTracking().Where(l => l.OrderId == id).OrderBy(l => l.Description).ToListAsync();
        ViewBag.Supplier = await db.Parties.AsNoTracking().Where(p => p.Id == o.SupplierId).Select(p => p.Code + " " + p.Name).FirstOrDefaultAsync() ?? "";
        ViewBag.Receipts = await db.GoodsReceipts.AsNoTracking().Where(r => r.OrderId == id).OrderBy(r => r.Number).ToListAsync();
        ViewBag.Bills = await db.SupplierBills.AsNoTracking().Where(b => b.SupplierId == o.SupplierId).OrderByDescending(b => b.Date).Take(10).ToListAsync();
        ViewBag.Tolerance = await Svc().ReceiptTolerancePctAsync();
        return View(o);
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> Confirm(Guid orderId)
    {
        try { var o = await Svc().ConfirmOrderAsync(orderId); TempData["Ok"] = o.Status; }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Order), new { id = orderId });
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> Receive(Guid orderId, DateOnly date, Guid[] lineId, decimal[] qty)
    {
        try
        {
            var lines = new List<(Guid, decimal)>();
            for (var i = 0; i < lineId.Length; i++)
            {
                var q = i < qty.Length ? qty[i] : 0m;
                if (q > 0) lines.Add((lineId[i], q));
            }
            var grn = await Svc().ReceiveAsync(orderId, date, lines);
            TempData["Ok"] = grn.Number;
        }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Order), new { id = orderId });
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> Bill(Guid orderId, DateOnly date, string supplierInvoiceNo, decimal vatPct, decimal withholdingPct, decimal? billedNet)
    {
        try
        {
            var (bill, warning) = await Svc().BillOrderAsync(orderId, date, supplierInvoiceNo, vatPct / 100m, withholdingPct / 100m, billedNet);
            TempData["Ok"] = warning ?? bill.SupplierInvoiceNo;
        }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Order), new { id = orderId });
    }
}
