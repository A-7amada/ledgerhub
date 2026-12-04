using LedgerHub.Domain.Inventory;
using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Services;

public record ValuationRow(string ItemCode, string WarehouseCode, decimal Quantity, decimal AvgCost, decimal Value);

/// <summary>LH-062 warehouses, stock moves and weighted average cost. Every move posts to the ledger (1400 inventory against 2010 or 5200).</summary>
public class InventoryService : TenantService
{
    public const string AllowNegativeKey = "inventory.allow_negative";
    private readonly LedgerService _gl;
    public InventoryService(TenantDbFactory f, Guid t, Guid? u = null) : base(f, t, u) { _gl = new LedgerService(f, t, u); }

    public async Task<Warehouse> AddWarehouseAsync(string code, string name)
    {
        await using var db = Db();
        var w = new Warehouse { TenantId = TenantId, Code = code, Name = name };
        db.Warehouses.Add(w);
        await db.SaveChangesAsync();
        return w;
    }

    public async Task SetAllowNegativeAsync(bool allow)
    {
        await using var db = Db();
        var s = await db.TenantSettings.FirstOrDefaultAsync(x => x.Key == AllowNegativeKey);
        if (s == null) db.TenantSettings.Add(new Domain.Finance.TenantSetting { TenantId = TenantId, Key = AllowNegativeKey, Value = allow ? "true" : "false" });
        else s.Value = allow ? "true" : "false";
        await db.SaveChangesAsync();
    }

    /// <summary>Receipt at a purchase cost. Recalculates the weighted average. Posts Dr 1400 / Cr 2010.</summary>
    public async Task<StockMove> ReceiveAsync(Guid itemId, Guid warehouseId, DateOnly date, decimal qty, decimal unitCost, string? reference = null)
    {
        if (qty <= 0) throw new DomainRuleException("Receipt quantity must be greater than zero.");
        if (unitCost < 0) throw new DomainRuleException("Unit cost cannot be negative.");
        await using var db = Db();
        var bal = await Balance(db, itemId, warehouseId);
        var newQty = bal.Quantity + qty;
        // With negative stock allowed the old value is negative; the average then follows the new receipt only.
        bal.AvgCost = bal.Quantity <= 0 ? unitCost : Math.Round((bal.Quantity * bal.AvgCost + qty * unitCost) / newQty, 6);
        bal.Quantity = newQty;
        var amount = Money.Round(qty * unitCost);
        var move = new StockMove { TenantId = TenantId, ItemId = itemId, WarehouseId = warehouseId, Date = date, Quantity = qty, UnitCost = unitCost, Kind = "Receipt", Reference = reference };
        if (amount > 0)
        {
            var j = await _gl.PostAsync(date, $"Stock receipt {reference}".Trim(), new[] { new PostingLine("1400", amount, 0), new PostingLine("2010", 0, amount) }, "stock_move", move.Id);
            move.JournalId = j.Id;
        }
        db.StockMoves.Add(move);
        await db.SaveChangesAsync();
        return move;
    }

    /// <summary>Issue at the current average cost. Blocked when it would drive stock below zero, unless the setting allows it. Posts Dr 5200 / Cr 1400.</summary>
    public async Task<StockMove> IssueAsync(Guid itemId, Guid warehouseId, DateOnly date, decimal qty, string? reference = null)
    {
        if (qty <= 0) throw new DomainRuleException("Issue quantity must be greater than zero.");
        await using var db = Db();
        var bal = await Balance(db, itemId, warehouseId);
        var allow = (await db.TenantSettings.AsNoTracking().FirstOrDefaultAsync(x => x.Key == AllowNegativeKey))?.Value == "true";
        if (!allow && bal.Quantity < qty) throw new DomainRuleException($"Insufficient stock: {bal.Quantity:0.####} on hand, {qty:0.####} requested.");
        var cost = bal.AvgCost;
        bal.Quantity -= qty;
        var amount = Money.Round(qty * cost);
        var move = new StockMove { TenantId = TenantId, ItemId = itemId, WarehouseId = warehouseId, Date = date, Quantity = -qty, UnitCost = cost, Kind = "Issue", Reference = reference };
        if (amount > 0)
        {
            var j = await _gl.PostAsync(date, $"Stock issue {reference}".Trim(), new[] { new PostingLine("5200", amount, 0), new PostingLine("1400", 0, amount) }, "stock_move", move.Id);
            move.JournalId = j.Id;
        }
        db.StockMoves.Add(move);
        await db.SaveChangesAsync();
        return move;
    }

    private async Task<StockBalance> Balance(AppDbContext db, Guid itemId, Guid wh)
    {
        var b = await db.StockBalances.FirstOrDefaultAsync(x => x.ItemId == itemId && x.WarehouseId == wh);
        if (b == null) { b = new StockBalance { TenantId = TenantId, ItemId = itemId, WarehouseId = wh }; db.StockBalances.Add(b); }
        return b;
    }

    public async Task<List<ValuationRow>> ValuationAsync()
    {
        await using var db = Db();
        var rows = await (from b in db.StockBalances.AsNoTracking()
                          join i in db.Items on b.ItemId equals i.Id
                          join w in db.Warehouses on b.WarehouseId equals w.Id
                          where b.Quantity != 0
                          orderby i.Code, w.Code
                          select new { i.Code, W = w.Code, b.Quantity, b.AvgCost }).ToListAsync();
        return rows.Select(r => new ValuationRow(r.Code, r.W, r.Quantity, r.AvgCost, Money.Round(r.Quantity * r.AvgCost))).ToList();
    }
}
