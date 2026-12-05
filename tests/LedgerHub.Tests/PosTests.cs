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
        await new ApprovalService(f.Factory, t).AddChainAsync("sales_invoice", 1000, null, (1, role, null));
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
}
