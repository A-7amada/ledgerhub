using LedgerHub.Application;
using LedgerHub.Domain.Identity;
using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Persistence;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Web.Controllers;

/// <summary>Inventory screen (LH-062): warehouses, items, receipts, issues and the valuation report.</summary>
[RequirePermission(Permissions.FinanceView)]
public class InventoryController : Controller
{
    private readonly TenantDbFactory _f; private readonly ITenantContext _c;
    public InventoryController(TenantDbFactory f, ITenantContext c) { _f = f; _c = c; }
    private InventoryService Svc() => new(_f, _c.TenantId!.Value, _c.UserId);

    public async Task<IActionResult> Index()
    {
        await using var db = _f.Create(_c.TenantId!.Value, _c.UserId);
        ViewBag.Warehouses = await db.Warehouses.AsNoTracking().OrderBy(w => w.Code).ToListAsync();
        ViewBag.Items = await db.Items.AsNoTracking().OrderBy(i => i.Code).ToListAsync();
        ViewBag.Transfers = await db.StockTransfers.AsNoTracking().Where(t => t.Status == "InTransit").OrderBy(t => t.ShippedDate).ToListAsync();
        ViewBag.Stocktakes = await db.Stocktakes.AsNoTracking().Where(t => t.Status == "Open").OrderBy(t => t.Date).ToListAsync();
        ViewBag.StocktakeLines = await db.StocktakeLines.AsNoTracking().ToListAsync();
        ViewBag.Expiring = await Svc().ExpiringAsync(DateOnly.FromDateTime(DateTime.UtcNow), 30);
        ViewBag.Projects = await db.Projects.AsNoTracking().Where(p => p.Status == "Open").OrderBy(p => p.Code).ToListAsync();
        return View(await Svc().ValuationAsync());
    }

    private async Task<IActionResult> Run(Func<Task> act)
    {
        try { await act(); }
        catch (Exception ex) when (ex is DomainRuleException || ex is InvalidOperationException || ex is DbUpdateException) { TempData["Error"] = ex is DbUpdateException ? "Could not save (duplicate code?)." : ex.Message; }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public Task<IActionResult> AddWarehouse(string code, string name) => Run(() => Svc().AddWarehouseAsync(code, name));

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public Task<IActionResult> AddItem(string code, string nameEn, string? nameAr) => Run(async () =>
    {
        var items = new ItemService(_f, _c.TenantId!.Value, _c.UserId);
        await using var db = _f.Create(_c.TenantId!.Value, _c.UserId);
        var unit = await db.Units.AsNoTracking().OrderBy(u => u.Code).FirstOrDefaultAsync() ?? await items.AddUnitAsync("PC", "Piece");
        await items.AddItemAsync(code, string.IsNullOrWhiteSpace(nameAr) ? nameEn : nameAr, nameEn, unit.Id, null);
    });

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public Task<IActionResult> Receive(Guid itemId, Guid warehouseId, DateOnly date, decimal qty, decimal unitCost) => Run(() => Svc().ReceiveAsync(itemId, warehouseId, date, qty, unitCost, "UI"));

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public Task<IActionResult> Issue(Guid itemId, Guid warehouseId, DateOnly date, decimal qty, Guid? projectId) => Run(() => Svc().IssueAsync(itemId, warehouseId, date, qty, "UI", projectId));

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public Task<IActionResult> Ship(Guid itemId, Guid warehouseId, Guid toWarehouseId, DateOnly date, decimal qty) => Run(() => Svc().ShipAsync(itemId, warehouseId, toWarehouseId, date, qty));

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public Task<IActionResult> ReceiveTransfer(Guid id) => Run(() => Svc().ReceiveTransferAsync(id, DateOnly.FromDateTime(DateTime.UtcNow)));

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public Task<IActionResult> StartStocktake(Guid warehouseId, DateOnly date) => Run(() => Svc().StartStocktakeAsync(warehouseId, date));

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public Task<IActionResult> Count(Guid stocktakeId, Guid itemId, decimal counted) => Run(() => Svc().CountAsync(stocktakeId, itemId, counted));

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public Task<IActionResult> ApproveStocktake(Guid id) => Run(() => Svc().ApproveStocktakeAsync(id, _c.UserId!.Value));

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public Task<IActionResult> ReceiveBatch(Guid itemId, Guid warehouseId, DateOnly date, decimal qty, decimal unitCost, string batchNo, DateOnly expiry) => Run(() => Svc().ReceiveBatchAsync(itemId, warehouseId, date, qty, unitCost, batchNo, expiry));

    [HttpPost, RequirePermission(Permissions.FinancePost)]
    public Task<IActionResult> IssueFefo(Guid itemId, Guid warehouseId, DateOnly date, decimal qty) => Run(() => Svc().IssueFefoAsync(itemId, warehouseId, date, qty));
}
