using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-062
public class InventoryTests
{
    private static async Task<(S2Fixture f, Guid t, InventoryService inv, Guid item, Guid wh)> Setup()
    {
        var f = new S2Fixture(); var (t, _, _) = await f.Company();
        var items = new ItemService(f.Factory, t);
        var u = await items.AddUnitAsync("PC", "Piece");
        var item = await items.AddItemAsync("I1", "صنف", "Item", u.Id, null);
        var inv = new InventoryService(f.Factory, t);
        var wh = await inv.AddWarehouseAsync("W1", "Main");
        return (f, t, inv, item.Id, wh.Id);
    }
    private static readonly DateOnly D = new(2026, 12, 10);

    [Fact]
    public async Task T1_weighted_average_is_recalculated_on_receipt_and_issue_uses_it()
    {
        var (f, _, inv, item, wh) = await Setup(); await using var _ = f;
        await inv.ReceiveAsync(item, wh, D, 10, 10m);
        await inv.ReceiveAsync(item, wh, D, 10, 20m);
        var v = Assert.Single(await inv.ValuationAsync());
        Assert.Equal(15m, v.AvgCost); Assert.Equal(20m, v.Quantity); Assert.Equal(300m, v.Value);
        var issue = await inv.IssueAsync(item, wh, D, 5);
        Assert.Equal(-5m, issue.Quantity); Assert.Equal(15m, issue.UnitCost);
        Assert.Equal(225m, Assert.Single(await inv.ValuationAsync()).Value);
    }

    [Fact]
    public async Task T2_negative_stock_is_blocked_unless_the_setting_allows_it()
    {
        var (f, _, inv, item, wh) = await Setup(); await using var _ = f;
        await inv.ReceiveAsync(item, wh, D, 2, 10m);
        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => inv.IssueAsync(item, wh, D, 3));
        Assert.Contains("Insufficient stock", ex.Message);
        await inv.SetAllowNegativeAsync(true);
        await inv.IssueAsync(item, wh, D, 3);
        Assert.Equal(-1m, Assert.Single(await inv.ValuationAsync()).Quantity);
    }

    [Fact]
    public async Task T3_valuation_report_equals_the_ledger_balance_of_1400()
    {
        var (f, t, inv, item, wh) = await Setup(); await using var _ = f;
        await inv.ReceiveAsync(item, wh, D, 10, 10m);
        await inv.ReceiveAsync(item, wh, D, 10, 20m);
        await inv.IssueAsync(item, wh, D, 7);
        var valuation = (await inv.ValuationAsync()).Sum(r => r.Value);
        await using var db = f.Factory.Create(t);
        var acc = await db.Accounts.FirstAsync(a => a.Code == "1400");
        var gl = await db.JournalLines.Where(l => l.AccountId == acc.Id).SumAsync(l => l.Debit - l.Credit);
        Assert.Equal(valuation, gl);
    }

    [Fact]
    public async Task Upgrade_adds_inventory_accounts_and_move_without_cost_posts_nothing()
    {
        var (f, t, inv, item, wh) = await Setup(); await using var _ = f;
        var m = await inv.ReceiveAsync(item, wh, D, 1, 0m);
        Assert.Null(m.JournalId);
        await using var db = f.Factory.Create(t);
        foreach (var c in new[] { "1400", "2010", "5200" }) Assert.True(await db.Accounts.AnyAsync(a => a.Code == c));
    }

    // LH-066
    [Fact]
    public async Task Transfer_goes_in_transit_then_receive_completes_and_value_still_ties_to_gl()
    {
        var (f, t, inv, item, wh) = await Setup(); await using var _ = f;
        var w2 = (await inv.AddWarehouseAsync("W2", "Branch")).Id;
        await inv.ReceiveAsync(item, wh, D, 10, 10m);
        var tr = await inv.ShipAsync(item, wh, w2, D, 4);
        Assert.Equal("InTransit", tr.Status);
        var mid = await inv.ValuationAsync();
        Assert.Contains(mid, r => r.WarehouseCode == "IN-TRANSIT" && r.Quantity == 4m);
        Assert.Equal(100m, mid.Sum(r => r.Value));
        await inv.ReceiveTransferAsync(tr.Id, D);
        var end = await inv.ValuationAsync();
        Assert.DoesNotContain(end, r => r.WarehouseCode == "IN-TRANSIT");
        Assert.Equal(4m, end.Single(r => r.WarehouseCode == "W2").Quantity);
        Assert.Equal(10m, end.Single(r => r.WarehouseCode == "W2").AvgCost);
        Assert.Equal(100m, end.Sum(r => r.Value));
        await using var db = f.Factory.Create(t);
        var acc = await db.Accounts.FirstAsync(a => a.Code == "1400");
        Assert.Equal(100m, await db.JournalLines.Where(l => l.AccountId == acc.Id).SumAsync(l => l.Debit - l.Credit));
        await Assert.ThrowsAsync<DomainRuleException>(() => inv.ReceiveTransferAsync(tr.Id, D));
    }

    [Fact]
    public async Task Transfer_more_than_on_hand_or_to_same_warehouse_is_refused()
    {
        var (f, _, inv, item, wh) = await Setup(); await using var _ = f;
        var w2 = (await inv.AddWarehouseAsync("W2", "Branch")).Id;
        await inv.ReceiveAsync(item, wh, D, 2, 10m);
        await Assert.ThrowsAsync<DomainRuleException>(() => inv.ShipAsync(item, wh, w2, D, 3));
        await Assert.ThrowsAsync<DomainRuleException>(() => inv.ShipAsync(item, wh, wh, D, 1));
    }

    // LH-064
    [Fact]
    public async Task Stocktake_T1_variance_posts_adjustment_after_second_user_approves_T2_unapproved_posts_nothing()
    {
        var (f, t, _, item, wh) = await Setup(); await using var _ = f;
        var (_, admin, _) = (t, Guid.NewGuid(), 0);
        var creator = Guid.NewGuid(); var approver = Guid.NewGuid();
        var inv = new InventoryService(f.Factory, t, creator);
        await inv.ReceiveAsync(item, wh, D, 10, 10m);
        var st = await inv.StartStocktakeAsync(wh, D);
        await inv.CountAsync(st.Id, item, 8m);
        await using (var db0 = f.Factory.Create(t))
        {
            var acc0 = await db0.Accounts.FirstAsync(a => a.Code == "1400");
            Assert.Equal(100m, await db0.JournalLines.Where(l => l.AccountId == acc0.Id).SumAsync(l => l.Debit - l.Credit)); // T2: nothing posted yet
        }
        await Assert.ThrowsAsync<DomainRuleException>(() => inv.ApproveStocktakeAsync(st.Id, creator));
        Assert.Equal(1, await new InventoryService(f.Factory, t, approver).ApproveStocktakeAsync(st.Id, approver));
        var v = Assert.Single(await inv.ValuationAsync());
        Assert.Equal(8m, v.Quantity); Assert.Equal(80m, v.Value);
        await using var db = f.Factory.Create(t);
        var acc = await db.Accounts.FirstAsync(a => a.Code == "1400");
        Assert.Equal(80m, await db.JournalLines.Where(l => l.AccountId == acc.Id).SumAsync(l => l.Debit - l.Credit));
        await Assert.ThrowsAsync<DomainRuleException>(() => inv.ApproveStocktakeAsync(st.Id, approver));
    }

    // LH-065
    [Fact]
    public async Task Batches_T1_fefo_order_T2_expired_not_pickable_and_expiry_alert()
    {
        var (f, _, inv, item, wh) = await Setup(); await using var _ = f;
        await inv.ReceiveBatchAsync(item, wh, D, 5, 10m, "B-LATE", new DateOnly(2027, 6, 30));
        await inv.ReceiveBatchAsync(item, wh, D, 5, 10m, "B-SOON", new DateOnly(2026, 12, 20));
        await inv.ReceiveBatchAsync(item, wh, D, 5, 10m, "B-OLD", new DateOnly(2026, 12, 1)); // expired on the issue date
        var used = await inv.IssueFefoAsync(item, wh, D, 7);
        Assert.Equal(new[] { ("B-SOON", 5m), ("B-LATE", 2m) }, used.ToArray());
        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => inv.IssueFefoAsync(item, wh, D, 4)); // only 3 unexpired left, B-OLD is expired
        Assert.Contains("unexpired", ex.Message);
        var alert = await inv.ExpiringAsync(D, 30);
        Assert.Contains(alert, b => b.BatchNo == "B-OLD");
        Assert.DoesNotContain(alert, b => b.BatchNo == "B-SOON"); // emptied
        Assert.DoesNotContain(alert, b => b.BatchNo == "B-LATE");
    }

    [Fact]
    public async Task T6_an_empty_item_or_warehouse_is_refused()
    {
        var (f, _, inv, item, wh) = await Setup(); await using var _ = f;
        var noItem = await Assert.ThrowsAsync<DomainRuleException>(() => inv.IssueAsync(Guid.Empty, wh, D, 1));
        Assert.Contains("item", noItem.Message, StringComparison.OrdinalIgnoreCase);
        var noWh = await Assert.ThrowsAsync<DomainRuleException>(() => inv.ReceiveAsync(item, Guid.Empty, D, 1, 10m));
        Assert.Contains("warehouse", noWh.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(await inv.ValuationAsync());
    }
}
