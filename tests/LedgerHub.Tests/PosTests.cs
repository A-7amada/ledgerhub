using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Tests;

// LH-149 point of sale counter sale. Test cases T1-T3 are written in docs/stories/SPRINT-14-POS.md.
public class PosTests
{
    private static readonly DateOnly D = new(2026, 12, 10);

    private static async Task<(S2Fixture f, Guid t, Guid role, Guid cust, Guid item, Guid wh)> Setup()
    {
        var f = new S2Fixture(); var (t, _, role) = await f.Company();
        var items = new ItemService(f.Factory, t);
        var u = await items.AddUnitAsync("PC", "Piece");
        var item = await items.AddItemAsync("I1", "صنف", "Item", u.Id, null);
        var inv = new InventoryService(f.Factory, t);
        var wh = await inv.AddWarehouseAsync("W1", "Main");
        await inv.ReceiveAsync(item.Id, wh.Id, D, 10, 100);
        var cust = (await new PartyService(f.Factory, t).AddAsync("Customer", "C1", "Cust", "123456789", 0, 30)).Party.Id;
        return (f, t, role, cust, item.Id, wh.Id);
    }

    private static async Task<decimal> TillAsync(S2Fixture f, Guid t)
    {
        var rows = await new ReportService(f.Factory, t).TrialBalanceAsync(D, D);
        return rows.Where(r => r.Code == "1000").Sum(r => r.Balance);
    }

    private static async Task<decimal> StockAsync(S2Fixture f, Guid t, string itemCode)
    {
        var rows = await new InventoryService(f.Factory, t).ValuationAsync();
        return rows.Where(r => r.ItemCode == itemCode).Sum(r => r.Quantity);
    }

    // T1 a counter sale posts, issues and takes the cash.
    [Fact]
    public async Task T1_counter_sale_posts_issues_and_collects()
    {
        var (f, t, _, cust, item, wh) = await Setup();
        var before = await TillAsync(f, t);
        var pos = new PosService(f.Factory, t);
        var sale = await pos.SellAsync(cust, wh, D, new[] { new PosLine(item, 2, 150, 14) });

        Assert.Equal(342.00m, sale.Total);
        await using (var db = f.Factory.Create(t))
        {
            var inv = await db.SalesInvoices.FirstAsync(x => x.Id == sale.InvoiceId);
            Assert.Equal("Posted", inv.Status);
        }
        Assert.Equal(0m, await new SalesService(f.Factory, t).OutstandingAsync(sale.InvoiceId));
        Assert.Equal(8m, await StockAsync(f, t, "I1"));
        Assert.Equal(before + 342.00m, await TillAsync(f, t));
    }

    // T2 a sale over the approval threshold stops cleanly.
    [Fact]
    public async Task T2_sale_over_threshold_stops_without_moving_stock_or_cash()
    {
        var (f, t, role, cust, item, wh) = await Setup();
        await new ApprovalService(f.Factory, t).AddChainAsync("sales_invoice", 300, null, (1, role, null));
        var before = await TillAsync(f, t);
        var pos = new PosService(f.Factory, t);

        var ex = await Assert.ThrowsAsync<DomainRuleException>(() =>
            pos.SellAsync(cust, wh, D, new[] { new PosLine(item, 10, 150, 14) }));
        Assert.Contains("approval", ex.Message, StringComparison.OrdinalIgnoreCase);

        await using (var db = f.Factory.Create(t))
        {
            var inv = await db.SalesInvoices.SingleAsync();
            Assert.Equal("PendingApproval", inv.Status);
            Assert.Equal(0, await db.Receipts.CountAsync());
            Assert.Equal(0, await db.StockMoves.CountAsync(m => m.Reference != null && m.Reference == inv.Number));
        }
        Assert.Equal(10m, await StockAsync(f, t, "I1"));
        Assert.Equal(before, await TillAsync(f, t));
    }

    // T3 bad input writes nothing.
    [Fact]
    public async Task T3_bad_input_writes_nothing()
    {
        var (f, t, _, cust, item, wh) = await Setup();
        var before = await TillAsync(f, t);
        var pos = new PosService(f.Factory, t);

        await Assert.ThrowsAsync<DomainRuleException>(() => pos.SellAsync(cust, wh, D, new[] { new PosLine(Guid.NewGuid(), 1, 150, 14) }));
        await Assert.ThrowsAsync<DomainRuleException>(() => pos.SellAsync(cust, wh, D, new[] { new PosLine(item, 0, 150, 14) }));
        await Assert.ThrowsAsync<DomainRuleException>(() => pos.SellAsync(cust, wh, D, Array.Empty<PosLine>()));

        await using (var db = f.Factory.Create(t))
        {
            Assert.Equal(0, await db.SalesInvoices.CountAsync());
            Assert.Equal(0, await db.Receipts.CountAsync());
        }
        Assert.Equal(10m, await StockAsync(f, t, "I1"));
        Assert.Equal(before, await TillAsync(f, t));
    }

    // LH-152 T1 a sale over the threshold is listed at the counter and moves nothing.
    [Fact]
    public async Task T6_a_sale_over_the_threshold_is_listed_at_the_counter()
    {
        var (f, t, role, cust, item, wh) = await Setup();
        await new ApprovalService(f.Factory, t).AddChainAsync("sales_invoice", 300, null, (1, role, null));
        var pos = new PosService(f.Factory, t);
        await Assert.ThrowsAsync<DomainRuleException>(() => pos.SellAsync(cust, wh, D, new[] { new PosLine(item, 2, 150, 14) }));

        var waiting = await pos.WaitingAsync();
        Assert.Single(waiting);
        Assert.Equal(342.00m, waiting[0].Total);
        Assert.Equal("Pending", waiting[0].Status);
        Assert.Contains("C1", waiting[0].Customer);
        await using var db = f.Factory.Create(t);
        Assert.Equal(0, await db.Receipts.CountAsync());
        Assert.Equal(10m, await StockAsync(f, t, "I1"));
    }

    // LH-152 T2 finishing after approval posts, issues and collects.
    [Fact]
    public async Task T7_finishing_after_approval_completes_the_sale()
    {
        var (f, t, role, cust, item, wh) = await Setup();
        var approvals = new ApprovalService(f.Factory, t);
        await approvals.AddChainAsync("sales_invoice", 300, null, (1, role, null));
        var pos = new PosService(f.Factory, t);
        await Assert.ThrowsAsync<DomainRuleException>(() => pos.SellAsync(cust, wh, D, new[] { new PosLine(item, 2, 150, 14) }));
        var before = await TillAsync(f, t);

        Guid requestId;
        await using (var db = f.Factory.Create(t))
            requestId = (await db.SalesInvoices.SingleAsync()).ApprovalRequestId!.Value;
        Guid approver;
        await using (var db = f.Factory.Create(t))
            approver = (await db.Users.FirstAsync(u => u.UserName == "admin")).Id;
        await approvals.ApproveAsync(requestId, approver);

        var sale = await pos.FinishAsync((await pos.WaitingAsync())[0].InvoiceId);
        Assert.Equal(342.00m, sale.Total);
        await using (var db = f.Factory.Create(t))
        {
            Assert.Equal("Posted", (await db.SalesInvoices.SingleAsync()).Status);
            Assert.Equal(0, await db.PosTickets.CountAsync());
        }
        Assert.Equal(8m, await StockAsync(f, t, "I1"));
        Assert.Equal(before + 342.00m, await TillAsync(f, t));
        Assert.Empty(await pos.WaitingAsync());
    }

    // LH-152 T3 a pending approval refuses and changes nothing.
    [Fact]
    public async Task T8_a_pending_approval_refuses_and_changes_nothing()
    {
        var (f, t, role, cust, item, wh) = await Setup();
        await new ApprovalService(f.Factory, t).AddChainAsync("sales_invoice", 300, null, (1, role, null));
        var pos = new PosService(f.Factory, t);
        await Assert.ThrowsAsync<DomainRuleException>(() => pos.SellAsync(cust, wh, D, new[] { new PosLine(item, 2, 150, 14) }));
        var before = await TillAsync(f, t);

        var invoiceId = (await pos.WaitingAsync())[0].InvoiceId;
        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => pos.FinishAsync(invoiceId));
        Assert.Contains("approval", ex.Message, StringComparison.OrdinalIgnoreCase);
        await using (var db = f.Factory.Create(t))
        {
            Assert.Equal("PendingApproval", (await db.SalesInvoices.SingleAsync()).Status);
            Assert.Equal(1, await db.PosTickets.CountAsync());
            Assert.Equal(0, await db.Receipts.CountAsync());
        }
        Assert.Equal(10m, await StockAsync(f, t, "I1"));
        Assert.Equal(before, await TillAsync(f, t));
    }

    // LH-152 T4 a rejected approval cannot be finished.
    [Fact]
    public async Task T9_a_rejected_approval_cannot_be_finished()
    {
        var (f, t, role, cust, item, wh) = await Setup();
        var approvals = new ApprovalService(f.Factory, t);
        await approvals.AddChainAsync("sales_invoice", 300, null, (1, role, null));
        var pos = new PosService(f.Factory, t);
        await Assert.ThrowsAsync<DomainRuleException>(() => pos.SellAsync(cust, wh, D, new[] { new PosLine(item, 2, 150, 14) }));

        Guid requestId;
        await using (var db = f.Factory.Create(t))
            requestId = (await db.SalesInvoices.SingleAsync()).ApprovalRequestId!.Value;
        Guid approver;
        await using (var db = f.Factory.Create(t))
            approver = (await db.Users.FirstAsync(u => u.UserName == "admin")).Id;
        await approvals.RejectAsync(requestId, approver, "price too low");

        var waiting = await pos.WaitingAsync();
        Assert.Equal("Rejected", waiting[0].Status);
        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => pos.FinishAsync(waiting[0].InvoiceId));
        Assert.Contains("Rejected", ex.Message);
        await using (var db = f.Factory.Create(t))
        {
            Assert.Equal("PendingApproval", (await db.SalesInvoices.SingleAsync()).Status);
            Assert.Equal(0, await db.Receipts.CountAsync());
        }
        Assert.Equal(10m, await StockAsync(f, t, "I1"));
    }
}
