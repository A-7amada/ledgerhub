using LedgerHub.Application;
using LedgerHub.Domain.Identity;
using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Persistence;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Web.Controllers;

/// <summary>LH-060 trade flow screen: quotes, orders, deliveries and invoices for them.</summary>
[RequirePermission(Permissions.FinanceView)]
public class TradeController : Controller
{
    private readonly TenantDbFactory _f; private readonly ITenantContext _c;
    public TradeController(TenantDbFactory f, ITenantContext c) { _f = f; _c = c; }
    private TradeService Svc() => new(_f, _c.TenantId!.Value, _c.UserId);

    public async Task<IActionResult> Index()
    {
        await using var db = _f.Create(_c.TenantId!.Value, _c.UserId);
        ViewBag.Customers = await db.Parties.AsNoTracking().Where(p => p.Kind == "Customer").OrderBy(p => p.Code).Take(100).ToListAsync();
        ViewBag.Items = await db.Items.AsNoTracking().OrderBy(i => i.Code).Take(100).ToListAsync();
        ViewBag.Warehouses = await db.Warehouses.AsNoTracking().OrderBy(w => w.Code).ToListAsync();
        ViewBag.Names = await db.Parties.AsNoTracking().Select(p => new { p.Id, p.Name, p.Code }).ToDictionaryAsync(x => x.Id, x => x.Code + " " + x.Name);
        ViewBag.DiscountLimit = await Svc().DiscountLimitAsync();
        ViewBag.PriceLists = await db.PriceLists.AsNoTracking().OrderByDescending(p => p.ValidFrom).Take(10).ToListAsync();
        ViewBag.Quotes = await db.Quotes.AsNoTracking().OrderByDescending(q => q.Number).Take(25).ToListAsync();
        ViewBag.Orders = await db.SalesOrders.AsNoTracking().OrderByDescending(o => o.Number).Take(25).ToListAsync();
        return View();
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> CreateQuote(Guid customerId, DateOnly date, DateOnly validUntil, Guid? itemId, Guid? warehouseId, string? description, decimal qty, decimal unitPrice, decimal taxPct, decimal discountPct)
    {
        try
        {
            var q = await Svc().CreateQuoteAsync(customerId, date, validUntil,
                new[] { new TradeLine(itemId, warehouseId, string.IsNullOrWhiteSpace(description) ? "Item" : description!, qty, unitPrice, discountPct, taxPct / 100m) });
            TempData["Ok"] = q.Number;
        }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> SendQuote(Guid id) => await Act(id, q => Svc().SendQuoteAsync(q), nameof(Index));

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> AcceptQuote(Guid id, DateOnly date)
    {
        try { var q = await Svc().AcceptQuoteAsync(id, date); TempData["Ok"] = q.Number; }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> MakeOrder(Guid id, Guid? warehouseId)
    {
        try { var o = await Svc().OrderFromQuoteAsync(id, warehouseId); TempData["Ok"] = o.Number; }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    public async Task<IActionResult> Order(Guid id)
    {
        await using var db = _f.Create(_c.TenantId!.Value, _c.UserId);
        var o = await db.SalesOrders.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (o == null) return NotFound();
        ViewBag.Lines = await db.SalesOrderLines.AsNoTracking().Where(l => l.OrderId == id).OrderBy(l => l.Description).ToListAsync();
        ViewBag.Customer = await db.Parties.AsNoTracking().Where(p => p.Id == o.CustomerId).Select(p => p.Code + " " + p.Name).FirstOrDefaultAsync() ?? "";
        ViewBag.Deliveries = await db.DeliveryNotes.AsNoTracking().Where(d => d.OrderId == id).OrderBy(d => d.Number).ToListAsync();
        ViewBag.DiscountLimit = await Svc().DiscountLimitAsync();
        return View(o);
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> SetDiscount(Guid orderId, decimal discountPct)
    {
        try { var o = await Svc().SetOrderDiscountAsync(orderId, discountPct); TempData["Ok"] = o.Number; }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Order), new { id = orderId });
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> Confirm(Guid orderId)
    {
        try { var o = await Svc().ConfirmAsync(orderId, _c.UserId!.Value); TempData["Ok"] = o.Status; }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Order), new { id = orderId });
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> PostApproved(Guid orderId)
    {
        try { var o = await Svc().PostApprovedAsync(orderId); TempData["Ok"] = o.Status; }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Order), new { id = orderId });
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> Deliver(Guid orderId, DateOnly date, Guid[] lineId, decimal[] qty)
    {
        try
        {
            var lines = new List<(Guid, decimal)>();
            for (var i = 0; i < lineId.Length; i++)
            {
                var q = i < qty.Length ? qty[i] : 0m;
                if (q > 0) lines.Add((lineId[i], q));
            }
            var note = await Svc().DeliverAsync(orderId, date, lines);
            TempData["Ok"] = note.Number;
        }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Order), new { id = orderId });
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> Invoice(Guid orderId, DateOnly date)
    {
        try { var inv = await Svc().InvoiceAsync(orderId, date, _c.UserId!.Value); TempData["Ok"] = inv.Number; }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Order), new { id = orderId });
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public async Task<IActionResult> AddPriceList(string name, DateOnly from, DateOnly to, Guid itemId, decimal price)
    {
        try { var pl = await Svc().AddPriceListAsync(name, from, to, new[] { (itemId, price) }); TempData["Ok"] = pl.Name; }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> Act(Guid id, Func<Guid, Task<Domain.Ledger.Quote>> action, string back)
    {
        try { var q = await action(id); TempData["Ok"] = q.Number; }
        catch (DomainRuleException ex) { TempData["Error"] = ex.Message; }
        return RedirectToAction(back);
    }
}
