using LedgerHub.Domain.Finance;
using LedgerHub.Domain.Ledger;
using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-061 purchase request > order > receipt > bill
public class PurchasingTests
{
    static readonly DateOnly D = new(2026, 12, 10);

    private static async Task<(S2Fixture f, Guid t, Guid admin, Guid boss, Guid sup, Guid item, Guid wh)> Setup()
    {
        var f = new S2Fixture(); var (t, admin, role) = await f.Company();
        var boss = await f.User(t, "boss", role);
        var sup = (await new PartyService(f.Factory, t).AddAsync("Supplier", "S1", "Sup", "987654321", 0, 30)).Party.Id;
        var items = new ItemService(f.Factory, t);
        var u = await items.AddUnitAsync("PC", "Piece");
        var item = (await items.AddItemAsync("I1", "صنف", "Item", u.Id, null)).Id;
        var wh = (await new InventoryService(f.Factory, t).AddWarehouseAsync("W1", "Main")).Id;
        return (f, t, admin, boss, sup, item, wh);
    }

    private static async Task SetAsync(S2Fixture f, Guid t, string key, string value)
    {
        await using var db = f.Factory.Create(t);
        db.TenantSettings.Add(new TenantSetting { TenantId = t, Key = key, Value = value });
        await db.SaveChangesAsync();
    }

    private static PurchaseLine L(Guid item, Guid wh, decimal qty, decimal price) => new(item, wh, "Item", qty, price, 0.14m);

    private static async Task<PurchaseOrder> ConfirmedOrder(S2Fixture f, Guid t, Guid admin, Guid sup, Guid item, Guid wh, decimal qty = 10, decimal price = 50m)
    {
        var ps = new PurchasingService(f.Factory, t);
        var r = await ps.CreateRequestAsync(D, new[] { L(item, wh, qty, price) });
        r = await ps.SubmitRequestAsync(r.Id, admin);
        Assert.Equal("Approved", r.Status);
        var o = await ps.OrderFromRequestAsync(r.Id, sup);
        Assert.Equal("PO-00001", o.Number);
        return await ps.ConfirmOrderAsync(o.Id);
    }

    private static async Task<Guid> LineId(S2Fixture f, Guid t, Guid orderId)
    {
        await using var db = f.Factory.Create(t);
        return (await db.PurchaseOrderLines.FirstAsync(x => x.OrderId == orderId)).Id;
    }

    [Fact]
    public async Task T1_over_receipt_is_blocked_by_the_tolerance()
    {
        var (f, t, admin, _, sup, item, wh) = await Setup(); await using var _ = f;
        var o = await ConfirmedOrder(f, t, admin, sup, item, wh);
        var ps = new PurchasingService(f.Factory, t);
        var line = await LineId(f, t, o.Id);
        await using (var dbg = f.Factory.Create(t))
            Assert.Equal("Confirmed", (await dbg.PurchaseOrders.FirstAsync(x => x.Id == o.Id)).Status);

        var over = await Assert.ThrowsAsync<DomainRuleException>(() => ps.ReceiveAsync(o.Id, D, new[] { (line, 11m) }));
        Assert.Contains("may still arrive", over.Message);

        await SetAsync(f, t, PurchasingService.ReceiptToleranceKey, "5");
        Assert.Equal(5m, await ps.ReceiptTolerancePctAsync());
        await ps.ReceiveAsync(o.Id, D, new[] { (line, 9m) });
        var tooMuch = await Assert.ThrowsAsync<DomainRuleException>(() => ps.ReceiveAsync(o.Id, D, new[] { (line, 2m) }));
        Assert.Contains("may still arrive", tooMuch.Message);
        var last = await ps.ReceiveAsync(o.Id, D, new[] { (line, 1.5m) });
        Assert.Equal("GRN-00002", last.Number);
        Assert.Equal(10.5m, Assert.Single(await new InventoryService(f.Factory, t).ValuationAsync()).Quantity);

        await using var db = f.Factory.Create(t);
        Assert.Equal("Received", (await db.PurchaseOrders.FirstAsync(x => x.Id == o.Id)).Status);
    }

    [Fact]
    public async Task T2_three_way_match_flags_a_bill_that_differs_from_what_arrived()
    {
        var (f, t, admin, _, sup, item, wh) = await Setup(); await using var _ = f;
        var o = await ConfirmedOrder(f, t, admin, sup, item, wh);
        var ps = new PurchasingService(f.Factory, t);
        var line = await LineId(f, t, o.Id);
        await ps.ReceiveAsync(o.Id, D, new[] { (line, 5m) });

        var good = await ps.BillOrderAsync(o.Id, D, "SUP-A", 0.14m, 0m);
        Assert.Null(good.Warning);
        Assert.Equal(250m, good.Bill.Net);
        await using (var db = f.Factory.Create(t))
            Assert.Equal("Matched", (await db.SupplierBills.FirstAsync(x => x.Id == good.Bill.Id)).MatchStatus);

        await ps.ReceiveAsync(o.Id, D, new[] { (line, 5m) });
        var bad = await ps.BillOrderAsync(o.Id, D, "SUP-B", 0.14m, 0m, billedNet: 400m);
        Assert.NotNull(bad.Warning);
        Assert.Contains("mismatch", bad.Warning!);
        await using (var db = f.Factory.Create(t))
        {
            Assert.Equal("Mismatch", (await db.SupplierBills.FirstAsync(x => x.Id == bad.Bill.Id)).MatchStatus);
            Assert.Equal("Closed", (await db.PurchaseOrders.FirstAsync(x => x.Id == o.Id)).Status);
            Assert.Equal(10m, (await db.PurchaseOrderLines.FirstAsync(x => x.OrderId == o.Id)).BilledQty);
        }
        var again = await Assert.ThrowsAsync<DomainRuleException>(() => ps.BillOrderAsync(o.Id, D, "SUP-C", 0.14m, 0m));
        Assert.Contains("waiting to be billed", again.Message);
    }

    [Fact]
    public async Task T3_request_needs_its_approval_chain_before_it_orders()
    {
        var (f, t, admin, boss, sup, item, wh) = await Setup(); await using var _ = f;
        var ps = new PurchasingService(f.Factory, t);
        await using (var db = f.Factory.Create(t))
        {
            var role = (await db.Users.FirstAsync(u => u.Id == admin)).RoleId!.Value;
            await new ApprovalService(f.Factory, t).AddChainAsync("purchase_request", 100, null, (1, role, null));
        }
        var r = await ps.CreateRequestAsync(D, new[] { L(item, wh, 10, 50) });
        Assert.Equal("PRQ-00001", r.Number); Assert.Equal(570m, r.Total);
        r = await ps.SubmitRequestAsync(r.Id, admin);
        Assert.Equal("PendingApproval", r.Status);
        await Assert.ThrowsAsync<DomainRuleException>(() => ps.PostApprovedRequestAsync(r.Id));
        await Assert.ThrowsAsync<DomainRuleException>(() => ps.OrderFromRequestAsync(r.Id, sup));

        await new ApprovalService(f.Factory, t).ApproveAsync(r.ApprovalRequestId!.Value, boss);
        Assert.Equal("Approved", (await ps.PostApprovedRequestAsync(r.Id)).Status);
        var o = await ps.OrderFromRequestAsync(r.Id, sup);
        Assert.Equal(500m, o.Net); Assert.Equal(70m, o.Tax); Assert.Equal(570m, o.Total);
    }
}
