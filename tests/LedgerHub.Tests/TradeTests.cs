using LedgerHub.Domain.Ledger;
using LedgerHub.Domain.Master;
using LedgerHub.Domain.Workflow;
using LedgerHub.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-060 quote > order > delivery > invoice
public class TradeTests
{
    static readonly DateOnly D = new(2026, 12, 10);

    private static async Task<(S2Fixture f, Guid t, Guid admin, Guid boss, Guid cust, Guid item, Guid wh)> Setup(decimal stock = 20, decimal cost = 10m)
    {
        var f = new S2Fixture(); var (t, admin, role) = await f.Company();
        var boss = await f.User(t, "boss", role);
        var cust = (await new PartyService(f.Factory, t).AddAsync("Customer", "C1", "Cust", "123456789", 0, 30)).Party.Id;
        var items = new ItemService(f.Factory, t);
        var u = await items.AddUnitAsync("PC", "Piece");
        var item = (await items.AddItemAsync("I1", "صنف", "Item", u.Id, null)).Id;
        var inv = new InventoryService(f.Factory, t);
        var wh = (await inv.AddWarehouseAsync("W1", "Main")).Id;
        if (stock > 0) await inv.ReceiveAsync(item, wh, D, stock, cost);
        return (f, t, admin, boss, cust, item, wh);
    }

    private static TradeLine L(Guid item, Guid wh, decimal qty, decimal price, decimal tax = 0.14m, decimal disc = 0)
        => new(item, wh, "Item", qty, price, disc, tax);

    [Fact]
    public async Task T1_partial_delivery_then_invoice_the_remainder()
    {
        var (f, t, admin, _, cust, item, wh) = await Setup(); await using var _ = f;
        var tr = new TradeService(f.Factory, t);
        var q = await tr.CreateQuoteAsync(cust, D, D.AddDays(30), new[] { L(item, wh, 10, 100) });
        Assert.Equal("QTN-00001", q.Number); Assert.Equal(1000m, q.Net); Assert.Equal(140m, q.Tax); Assert.Equal(1140m, q.Total);
        await tr.SendQuoteAsync(q.Id);
        await tr.AcceptQuoteAsync(q.Id, D);
        var o = await tr.OrderFromQuoteAsync(q.Id, wh);
        Assert.Equal("SO-00001", o.Number);
        Assert.Equal("Confirmed", (await tr.ConfirmAsync(o.Id, admin)).Status);

        var note = await tr.DeliverAsync(o.Id, D, new[] { (LineId(f, t, o.Id), 4m) });
        Assert.Equal("DN-00001", note.Number);
        await using (var db = f.Factory.Create(t))
            Assert.Equal("PartiallyDelivered", (await db.SalesOrders.FirstAsync(x => x.Id == o.Id)).Status);
        Assert.Equal(16m, Assert.Single(await new InventoryService(f.Factory, t).ValuationAsync()).Quantity);

        var first = await tr.InvoiceAsync(o.Id, D, admin);
        Assert.Equal(400m, first.Net); Assert.Equal(56m, first.Tax); Assert.Equal(456m, first.Total);
        await using (var db = f.Factory.Create(t))
            Assert.Equal("PartiallyDelivered", (await db.SalesOrders.FirstAsync(x => x.Id == o.Id)).Status);

        await tr.DeliverAsync(o.Id, D, new[] { (LineId(f, t, o.Id), 6m) });
        Assert.Equal(10m, Assert.Single(await new InventoryService(f.Factory, t).ValuationAsync()).Quantity);
        var second = await tr.InvoiceAsync(o.Id, D, admin);
        Assert.Equal(600m, second.Net); Assert.Equal(84m, second.Tax); Assert.Equal(684m, second.Total);

        await using (var db = f.Factory.Create(t))
        {
            var stored = await db.SalesOrders.FirstAsync(x => x.Id == o.Id);
            Assert.Equal("Invoiced", stored.Status);
            var lines = await db.SalesOrderLines.Where(x => x.OrderId == o.Id).ToListAsync();
            Assert.Equal(10m, lines.Sum(x => x.InvoicedQty));
        }
        Assert.Equal(456m + 684m, 1140m);   // the two invoices add up to the quote
        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => tr.InvoiceAsync(o.Id, D, admin));
        Assert.Contains("already fully invoiced", ex.Message);
    }

    [Fact]
    public async Task T2_price_list_applies_only_inside_its_date_range()
    {
        var (f, t, _, _, _, item, _) = await Setup(stock: 0); await using var _ = f;
        var tr = new TradeService(f.Factory, t);
        await tr.AddPriceListAsync("H1 2026", new DateOnly(2026, 1, 1), new DateOnly(2026, 6, 30), new[] { (item, 120m) });
        await tr.AddPriceListAsync("H2 2026", new DateOnly(2026, 7, 1), new DateOnly(2026, 12, 31), new[] { (item, 100m) });

        Assert.Equal(120m, await tr.PriceOnAsync(item, new DateOnly(2026, 3, 15)));
        Assert.Equal(100m, await tr.PriceOnAsync(item, new DateOnly(2026, 9, 1)));
        Assert.Null(await tr.PriceOnAsync(item, new DateOnly(2025, 12, 31)));
        Assert.Null(await tr.PriceOnAsync(item, new DateOnly(2027, 1, 1)));

        // a later list that covers the same day wins
        await tr.AddPriceListAsync("June promo", new DateOnly(2026, 6, 1), new DateOnly(2026, 6, 30), new[] { (item, 110m) });
        Assert.Equal(110m, await tr.PriceOnAsync(item, new DateOnly(2026, 6, 15)));
        Assert.Equal(120m, await tr.PriceOnAsync(item, new DateOnly(2026, 5, 31)));

        var ex = await Assert.ThrowsAsync<DomainRuleException>(() =>
            tr.AddPriceListAsync("backwards", new DateOnly(2026, 5, 1), new DateOnly(2026, 4, 1), new[] { (item, 10m) }));
        Assert.Contains("end before it starts", ex.Message);
    }

    [Fact]
    public async Task T3_discount_over_the_limit_goes_to_the_approval_chain()
    {
        var (f, t, admin, boss, cust, item, wh) = await Setup(); await using var _ = f;
        var tr = new TradeService(f.Factory, t);
        var q = await tr.CreateQuoteAsync(cust, D, D.AddDays(30), new[] { L(item, wh, 10, 100, 0m) });
        await tr.SendQuoteAsync(q.Id); await tr.AcceptQuoteAsync(q.Id, D);
        var o = await tr.OrderFromQuoteAsync(q.Id, wh);
        Assert.Equal(10m, await tr.DiscountLimitAsync());

        // inside the limit: confirmed straight away
        await tr.SetOrderDiscountAsync(o.Id, 5m);
        Assert.Equal("Confirmed", (await tr.ConfirmAsync(o.Id, admin)).Status);

        // over the limit with no chain configured: refused with the reason
        var o2 = await tr.OrderFromQuoteAsync((await tr.AcceptQuoteAsync((await tr.SendQuoteAsync((await tr.CreateQuoteAsync(cust, D, D.AddDays(30), new[] { L(item, wh, 10, 100, 0m) })).Id)).Id, D)).Id, wh);
        await tr.SetOrderDiscountAsync(o2.Id, 15m);
        var noChain = await Assert.ThrowsAsync<DomainRuleException>(() => tr.ConfirmAsync(o2.Id, admin));
        Assert.Contains("no approval chain", noChain.Message);

        // with a chain: it waits for approval, then confirms
        await using (var db = f.Factory.Create(t))
        {
            var role = (await db.Users.FirstAsync(u => u.Id == admin)).RoleId!.Value;
            await new ApprovalService(f.Factory, t).AddChainAsync("sales_order", 0, null, (1, role, null));
        }
        var pending = await tr.ConfirmAsync(o2.Id, admin);
        Assert.Equal("PendingApproval", pending.Status);
        Assert.NotNull(pending.ApprovalRequestId);
        Assert.Equal(850m, pending.Total);                        // 1000 less 15%
        await Assert.ThrowsAsync<DomainRuleException>(() => tr.PostApprovedAsync(o2.Id));

        await new ApprovalService(f.Factory, t).ApproveAsync(pending.ApprovalRequestId!.Value, boss);
        Assert.Equal("Confirmed", (await tr.PostApprovedAsync(o2.Id)).Status);
    }

    [Fact]
    public async Task T4_status_flow_and_guards()
    {
        var (f, t, admin, _, cust, item, wh) = await Setup(stock: 5); await using var _ = f;
        var tr = new TradeService(f.Factory, t);
        var q = await tr.CreateQuoteAsync(cust, D, D.AddDays(5), new[] { L(item, wh, 4, 100) });
        Assert.Equal("Draft", q.Status);
        await Assert.ThrowsAsync<DomainRuleException>(() => tr.OrderFromQuoteAsync(q.Id, wh));   // not accepted yet
        await tr.SendQuoteAsync(q.Id);
        await Assert.ThrowsAsync<DomainRuleException>(() => tr.AcceptQuoteAsync(q.Id, D.AddDays(9))); // expired
        await using (var db = f.Factory.Create(t))
            Assert.Equal("Expired", (await db.Quotes.FirstAsync(x => x.Id == q.Id)).Status);

        var q2 = await tr.CreateQuoteAsync(cust, D, D.AddDays(30), new[] { L(item, wh, 4, 100) });
        await tr.SendQuoteAsync(q2.Id); await tr.AcceptQuoteAsync(q2.Id, D);
        var o = await tr.OrderFromQuoteAsync(q2.Id, wh);
        await Assert.ThrowsAsync<DomainRuleException>(() => tr.DeliverAsync(o.Id, D, new[] { (LineId(f, t, o.Id), 1m) })); // not confirmed
        await tr.ConfirmAsync(o.Id, admin);
        var over = await Assert.ThrowsAsync<DomainRuleException>(() => tr.DeliverAsync(o.Id, D, new[] { (LineId(f, t, o.Id), 5m) }));
        Assert.Contains("still to deliver", over.Message);
        await Assert.ThrowsAsync<DomainRuleException>(() => tr.InvoiceAsync(o.Id, D, admin));  // nothing delivered
    }

    private static Guid LineId(S2Fixture f, Guid t, Guid orderId)
    {
        using var db = f.Factory.Create(t);
        return db.SalesOrderLines.First(x => x.OrderId == orderId).Id;
    }
}
