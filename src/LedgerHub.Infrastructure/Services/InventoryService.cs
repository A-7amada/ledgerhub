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

    /// <summary>A stock move must name a real item and warehouse: an empty id used to write a junk move (found on staging, Dec 5).</summary>
    private static void EnsureRefs(Guid itemId, Guid warehouseId)
    {
        if (itemId == Guid.Empty) throw new DomainRuleException("Choose an item.");
        if (warehouseId == Guid.Empty) throw new DomainRuleException("Choose a warehouse.");
    }

    /// <summary>Receipt at a purchase cost. Recalculates the weighted average. Posts Dr 1400 / Cr 2010.</summary>
    public async Task<StockMove> ReceiveAsync(Guid itemId, Guid warehouseId, DateOnly date, decimal qty, decimal unitCost, string? reference = null)
    {
        EnsureRefs(itemId, warehouseId);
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

    /// <summary>LH-063: goods coming back from a customer. Adds the quantity at its cost and posts Dr 1400 / Cr 5200, reversing the cost of the sale.</summary>
    public async Task<StockMove> ReturnInAsync(Guid itemId, Guid warehouseId, DateOnly date, decimal qty, decimal unitCost, string? reference = null)
    {
        EnsureRefs(itemId, warehouseId);
        if (qty <= 0) throw new DomainRuleException("Return quantity must be greater than zero.");
        await using var db = Db();
        var bal = await Balance(db, itemId, warehouseId);
        // A zero cost means "value it at the current average", which is what a customer return is worth on the shelf.
        var cost = unitCost > 0 ? unitCost : bal.AvgCost;
        var newQty = bal.Quantity + qty;
        bal.AvgCost = bal.Quantity <= 0 ? cost : Math.Round((bal.Quantity * bal.AvgCost + qty * cost) / newQty, 6);
        bal.Quantity = newQty;
        var amount = Money.Round(qty * cost);
        var move = new StockMove { TenantId = TenantId, ItemId = itemId, WarehouseId = warehouseId, Date = date, Quantity = qty, UnitCost = cost, Kind = "SalesReturn", Reference = reference };
        if (amount > 0)
        {
            var j = await _gl.PostAsync(date, $"Sales return {reference}".Trim(), new[] { new PostingLine("1400", amount, 0), new PostingLine("5200", 0, amount) }, "stock_move", move.Id);
            move.JournalId = j.Id;
        }
        db.StockMoves.Add(move);
        await db.SaveChangesAsync();
        return move;
    }

    /// <summary>LH-063: goods going back to a supplier. Removes the quantity at the average cost and posts Dr 5200 / Cr 1400.</summary>
    public async Task<StockMove> ReturnOutAsync(Guid itemId, Guid warehouseId, DateOnly date, decimal qty, string? reference = null)
    {
        EnsureRefs(itemId, warehouseId);
        if (qty <= 0) throw new DomainRuleException("Return quantity must be greater than zero.");
        await using var db = Db();
        var bal = await Balance(db, itemId, warehouseId);
        if (bal.Quantity < qty) throw new DomainRuleException($"Insufficient stock: {bal.Quantity:0.####} on hand, {qty:0.####} requested.");
        var cost = bal.AvgCost;
        bal.Quantity -= qty;
        var amount = Money.Round(qty * cost);
        var move = new StockMove { TenantId = TenantId, ItemId = itemId, WarehouseId = warehouseId, Date = date, Quantity = -qty, UnitCost = cost, Kind = "PurchaseReturn", Reference = reference };
        if (amount > 0)
        {
            var j = await _gl.PostAsync(date, $"Purchase return {reference}".Trim(), new[] { new PostingLine("5200", amount, 0), new PostingLine("1400", 0, amount) }, "stock_move", move.Id);
            move.JournalId = j.Id;
        }
        db.StockMoves.Add(move);
        await db.SaveChangesAsync();
        return move;
    }

    /// <summary>Issue at the current average cost. Blocked when it would drive stock below zero, unless the setting allows it. Posts Dr 5200 / Cr 1400.</summary>
    public async Task<StockMove> IssueAsync(Guid itemId, Guid warehouseId, DateOnly date, decimal qty, string? reference = null, Guid? projectId = null)
    {
        EnsureRefs(itemId, warehouseId);
        if (qty <= 0) throw new DomainRuleException("Issue quantity must be greater than zero.");
        await using var db = Db();
        var bal = await Balance(db, itemId, warehouseId);
        var allow = (await db.TenantSettings.AsNoTracking().FirstOrDefaultAsync(x => x.Key == AllowNegativeKey))?.Value == "true";
        if (!allow && bal.Quantity < qty) throw new DomainRuleException($"Insufficient stock: {bal.Quantity:0.####} on hand, {qty:0.####} requested.");
        var cost = bal.AvgCost;
        bal.Quantity -= qty;
        var amount = Money.Round(qty * cost);
        var move = new StockMove { TenantId = TenantId, ItemId = itemId, WarehouseId = warehouseId, Date = date, Quantity = -qty, UnitCost = cost, Kind = "Issue", Reference = reference, ProjectId = projectId };
        if (amount > 0)
        {
            var j = await _gl.PostAsync(date, $"Stock issue {reference}".Trim(), new[] { new PostingLine("5200", amount, 0), new PostingLine("1400", 0, amount) }, "stock_move", move.Id);
            move.JournalId = j.Id;
        }
        db.StockMoves.Add(move);
        await db.SaveChangesAsync();
        return move;
    }

    /// <summary>Ships goods out of a warehouse at its average cost. No ledger entry: the value stays in 1400 while in transit.</summary>
    public async Task<StockTransfer> ShipAsync(Guid itemId, Guid fromWh, Guid toWh, DateOnly date, decimal qty)
    {
        EnsureRefs(itemId, fromWh);
        if (qty <= 0) throw new DomainRuleException("Transfer quantity must be greater than zero.");
        if (fromWh == toWh) throw new DomainRuleException("Source and destination warehouse must differ.");
        await using var db = Db();
        var bal = await Balance(db, itemId, fromWh);
        var allow = (await db.TenantSettings.AsNoTracking().FirstOrDefaultAsync(x => x.Key == AllowNegativeKey))?.Value == "true";
        if (!allow && bal.Quantity < qty) throw new DomainRuleException($"Insufficient stock: {bal.Quantity:0.####} on hand, {qty:0.####} requested.");
        bal.Quantity -= qty;
        var t = new StockTransfer { TenantId = TenantId, ItemId = itemId, FromWarehouseId = fromWh, ToWarehouseId = toWh, Quantity = qty, UnitCost = bal.AvgCost, ShippedDate = date };
        db.StockTransfers.Add(t);
        db.StockMoves.Add(new StockMove { TenantId = TenantId, ItemId = itemId, WarehouseId = fromWh, Date = date, Quantity = -qty, UnitCost = bal.AvgCost, Kind = "TransferOut", Reference = t.Id.ToString() });
        await db.SaveChangesAsync();
        return t;
    }

    /// <summary>Receives a transfer into the destination, recalculating its average with the carried cost. Once only.</summary>
    public async Task<StockTransfer> ReceiveTransferAsync(Guid transferId, DateOnly date)
    {
        await using var db = Db();
        var t = await db.StockTransfers.FirstAsync(x => x.Id == transferId);
        if (t.Status != "InTransit") throw new DomainRuleException("This transfer was already received.");
        var bal = await Balance(db, t.ItemId, t.ToWarehouseId);
        var newQty = bal.Quantity + t.Quantity;
        bal.AvgCost = bal.Quantity <= 0 ? t.UnitCost : Math.Round((bal.Quantity * bal.AvgCost + t.Quantity * t.UnitCost) / newQty, 6);
        bal.Quantity = newQty;
        t.Status = "Received"; t.ReceivedDate = date;
        db.StockMoves.Add(new StockMove { TenantId = TenantId, ItemId = t.ItemId, WarehouseId = t.ToWarehouseId, Date = date, Quantity = t.Quantity, UnitCost = t.UnitCost, Kind = "TransferIn", Reference = t.Id.ToString() });
        await db.SaveChangesAsync();
        return t;
    }

    /// <summary>Receipt into a batch with an expiry date. Receiving the same batch number again adds to it.</summary>
    public async Task<StockMove> ReceiveBatchAsync(Guid itemId, Guid warehouseId, DateOnly date, decimal qty, decimal unitCost, string batchNo, DateOnly expiry)
    {
        if (string.IsNullOrWhiteSpace(batchNo)) throw new DomainRuleException("Batch number is required.");
        var move = await ReceiveAsync(itemId, warehouseId, date, qty, unitCost, batchNo);
        await using var db = Db();
        var b = await db.StockBatches.FirstOrDefaultAsync(x => x.ItemId == itemId && x.WarehouseId == warehouseId && x.BatchNo == batchNo);
        if (b == null) db.StockBatches.Add(new StockBatch { TenantId = TenantId, ItemId = itemId, WarehouseId = warehouseId, BatchNo = batchNo, Expiry = expiry, Quantity = qty });
        else { b.Quantity += qty; if (expiry < b.Expiry) b.Expiry = expiry; }
        await db.SaveChangesAsync();
        return move;
    }

    /// <summary>Issues from batches first-expired-first-out. Expired batches are never picked. Returns the batches used.</summary>
    public async Task<List<(string BatchNo, decimal Quantity)>> IssueFefoAsync(Guid itemId, Guid warehouseId, DateOnly date, decimal qty, string? reference = null)
    {
        if (qty <= 0) throw new DomainRuleException("Issue quantity must be greater than zero.");
        await using var db = Db();
        var batches = await db.StockBatches.Where(x => x.ItemId == itemId && x.WarehouseId == warehouseId && x.Quantity > 0 && x.Expiry >= date).OrderBy(x => x.Expiry).ThenBy(x => x.BatchNo).ToListAsync();
        if (batches.Sum(x => x.Quantity) < qty) throw new DomainRuleException($"Not enough unexpired batch stock: {batches.Sum(x => x.Quantity):0.####} available, {qty:0.####} requested.");
        var left = qty; var used = new List<(string, decimal)>();
        foreach (var b in batches)
        {
            if (left <= 0) break;
            var take = Math.Min(b.Quantity, left);
            b.Quantity -= take; left -= take; used.Add((b.BatchNo, take));
        }
        await db.SaveChangesAsync();
        await IssueAsync(itemId, warehouseId, date, qty, reference ?? string.Join(",", used.Select(u => u.Item1)));
        return used;
    }

    /// <summary>Batches that expire within the given number of days (or already have), with stock left.</summary>
    public async Task<List<StockBatch>> ExpiringAsync(DateOnly today, int withinDays)
    {
        await using var db = Db();
        var limit = today.AddDays(withinDays);
        return await db.StockBatches.AsNoTracking().Where(x => x.Quantity > 0 && x.Expiry <= limit).OrderBy(x => x.Expiry).ToListAsync();
    }

    /// <summary>Opens a count sheet with the system quantity of every item held in the warehouse.</summary>
    public async Task<Stocktake> StartStocktakeAsync(Guid warehouseId, DateOnly date)
    {
        await using var db = Db();
        var st = new Stocktake { TenantId = TenantId, WarehouseId = warehouseId, Date = date, CreatedBy = UserId };
        db.Stocktakes.Add(st);
        foreach (var b in await db.StockBalances.Where(x => x.WarehouseId == warehouseId).ToListAsync())
            db.StocktakeLines.Add(new StocktakeLine { TenantId = TenantId, StocktakeId = st.Id, ItemId = b.ItemId, SystemQty = b.Quantity });
        await db.SaveChangesAsync();
        return st;
    }

    public async Task CountAsync(Guid stocktakeId, Guid itemId, decimal counted)
    {
        if (counted < 0) throw new DomainRuleException("Counted quantity cannot be negative.");
        await using var db = Db();
        var st = await db.Stocktakes.FirstAsync(x => x.Id == stocktakeId);
        if (st.Status != "Open") throw new DomainRuleException("This stocktake is closed.");
        var line = await db.StocktakeLines.FirstOrDefaultAsync(x => x.StocktakeId == stocktakeId && x.ItemId == itemId);
        if (line == null) { line = new StocktakeLine { TenantId = TenantId, StocktakeId = stocktakeId, ItemId = itemId, SystemQty = 0 }; db.StocktakeLines.Add(line); }
        line.CountedQty = counted;
        await db.SaveChangesAsync();
    }

    /// <summary>Second-user approval. Posts one adjustment per counted line with a variance (gain Dr 1400 / Cr 5200, loss the reverse) at average cost.</summary>
    public async Task<int> ApproveStocktakeAsync(Guid stocktakeId, Guid approverId)
    {
        await using var db = Db();
        var st = await db.Stocktakes.FirstAsync(x => x.Id == stocktakeId);
        if (st.Status != "Open") throw new DomainRuleException("This stocktake is already approved.");
        if (st.CreatedBy == approverId) throw new DomainRuleException("The person who started the stocktake cannot approve it.");
        var lines = await db.StocktakeLines.Where(x => x.StocktakeId == stocktakeId && x.CountedQty != null).ToListAsync();
        var posted = 0;
        foreach (var l in lines)
        {
            var bal = await Balance(db, l.ItemId, st.WarehouseId);
            var diff = l.CountedQty!.Value - bal.Quantity;
            if (diff == 0) continue;
            var amount = Money.Round(Math.Abs(diff) * bal.AvgCost);
            var move = new StockMove { TenantId = TenantId, ItemId = l.ItemId, WarehouseId = st.WarehouseId, Date = st.Date, Quantity = diff, UnitCost = bal.AvgCost, Kind = "Stocktake", Reference = st.Id.ToString() };
            if (amount > 0)
            {
                var lines2 = diff > 0 ? new[] { new PostingLine("1400", amount, 0), new PostingLine("5200", 0, amount) }
                                      : new[] { new PostingLine("5200", amount, 0), new PostingLine("1400", 0, amount) };
                move.JournalId = (await _gl.PostAsync(st.Date, $"Stocktake adjustment {st.Date:yyyy-MM-dd}", lines2, "stocktake", st.Id)).Id;
            }
            bal.Quantity = l.CountedQty.Value;
            db.StockMoves.Add(move);
            posted++;
        }
        st.Status = "Approved"; st.ApprovedBy = approverId;
        await db.SaveChangesAsync();
        return posted;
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
        var list = rows.Select(r => new ValuationRow(r.Code, r.W, r.Quantity, r.AvgCost, Money.Round(r.Quantity * r.AvgCost))).ToList();
        var transit = await (from t in db.StockTransfers.AsNoTracking() join i in db.Items on t.ItemId equals i.Id where t.Status == "InTransit" select new { i.Code, t.Quantity, t.UnitCost }).ToListAsync();
        list.AddRange(transit.Select(t => new ValuationRow(t.Code, "IN-TRANSIT", t.Quantity, t.UnitCost, Money.Round(t.Quantity * t.UnitCost))));
        return list;
    }
}
