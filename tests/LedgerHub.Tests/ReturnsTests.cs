using System.Net;
using LedgerHub.Domain.Identity;
using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-063 returns and credit notes
public class ReturnsTests
{
    static readonly DateOnly D = new(2026, 12, 10);

    private static async Task<(S2Fixture f, Guid t, Guid admin, Guid cust, Guid item, Guid wh)> Setup()
    {
        var f = new S2Fixture(); var (t, admin, _) = await f.Company();
        var p = await new PartyService(f.Factory, t).AddAsync("Customer", "C1", "Cust", "123456789", 0, 30);
        var items = new ItemService(f.Factory, t);
        var u = await items.AddUnitAsync("PC", "Piece");
        var item = await items.AddItemAsync("I1", "صنف", "Item", u.Id, null);
        var wh = await new InventoryService(f.Factory, t).AddWarehouseAsync("W1", "Main");
        return (f, t, admin, p.Party.Id, item.Id, wh.Id);
    }

    [Fact]
    public async Task T1_sales_return_restores_stock_and_posts_the_reversal()
    {
        var (f, t, admin, cust, item, wh) = await Setup(); await using var _ = f;
        var inv = new InventoryService(f.Factory, t);
        await inv.ReceiveAsync(item, wh, D, 10, 50m);
        var s = new SalesService(f.Factory, t);
        var invoice = await s.SubmitAsync((await s.CreateDraftAsync(cust, D, new[] { new InvoiceLineInput("a", 2, 100, 0, 0.14m) })).Id, admin);
        Assert.Equal(228m, invoice.Total);

        var ret = await new ReturnService(f.Factory, t).SalesReturnAsync(invoice.Id, D, "damaged", new[] { new ReturnService.Line(item, wh, 1, 100, 0.14m) });

        Assert.Equal("SR-00001", ret.Number);
        Assert.Equal(100m, ret.Net); Assert.Equal(14m, ret.Tax); Assert.Equal(114m, ret.Total);
        Assert.NotNull(ret.JournalId); Assert.NotNull(ret.StockJournalId);
        Assert.Equal(11m, Assert.Single(await inv.ValuationAsync()).Quantity);

        var tb = await new ReportService(f.Factory, t).TrialBalanceAsync(D, D);
        Assert.Equal(100m, tb.First(r => r.Code == "4000").Debit);
        Assert.Equal(14m, tb.First(r => r.Code == "2200").Debit);
        Assert.Equal(114m, tb.First(r => r.Code == "1100").Credit);
        Assert.Equal(550m, tb.First(r => r.Code == "1400").Debit);   // 500 received + 50 back on the shelf
        Assert.Equal(50m, tb.First(r => r.Code == "5200").Credit);   // the cost of the sale comes back out of COGS
        Assert.Equal(tb.Sum(r => r.Debit), tb.Sum(r => r.Credit));
    }

    [Fact]
    public async Task T2_purchase_return_sends_stock_out_and_reverses_expense_vat_and_withholding()
    {
        var (f, t, _, _, item, wh) = await Setup(); await using var _ = f;
        var sup = await new PartyService(f.Factory, t).AddAsync("Supplier", "S1", "Sup", "987654321", 0, 30);
        var bill = (await new PurchasesService(f.Factory, t).RecordBillAsync(sup.Party.Id, "SUP-1", D, 500m, 0.14m, 0.01m)).Bill;
        var inv = new InventoryService(f.Factory, t);
        await inv.ReceiveAsync(item, wh, D, 10, 50m);

        var ret = await new ReturnService(f.Factory, t).PurchaseReturnAsync(bill.Id, D, "wrong size", new[] { new ReturnService.Line(item, wh, 2, 50, 0.14m) });

        Assert.Equal("PR-00001", ret.Number);
        Assert.Equal(100m, ret.Net); Assert.Equal(14m, ret.Tax); Assert.Equal(114m, ret.Total);
        Assert.Equal(8m, Assert.Single(await inv.ValuationAsync()).Quantity);

        var tb = await new ReportService(f.Factory, t).TrialBalanceAsync(D, D);
        Assert.Equal(113m, tb.First(r => r.Code == "2000").Debit);   // net + VAT - the withheld 1.00
        Assert.Equal(1m, tb.First(r => r.Code == "2300").Debit);
        Assert.Equal(100m, tb.First(r => r.Code == "5100").Credit);
        Assert.Equal(14m, tb.First(r => r.Code == "1200").Credit);
        Assert.Equal(tb.Sum(r => r.Debit), tb.Sum(r => r.Credit));
    }

    [Fact]
    public async Task T3_return_more_than_the_document_allows_is_blocked()
    {
        var (f, t, admin, cust, item, wh) = await Setup(); await using var _ = f;
        await new InventoryService(f.Factory, t).ReceiveAsync(item, wh, D, 10, 50m);
        var s = new SalesService(f.Factory, t);
        var invoice = await s.SubmitAsync((await s.CreateDraftAsync(cust, D, new[] { new InvoiceLineInput("a", 2, 100, 0, 0.14m) })).Id, admin);
        var rs = new ReturnService(f.Factory, t);

        var ex = await Assert.ThrowsAsync<DomainRuleException>(() =>
            rs.SalesReturnAsync(invoice.Id, D, "too much", new[] { new ReturnService.Line(item, wh, 3, 100, 0.14m) }));
        Assert.Contains("left on invoice", ex.Message);

        await rs.SalesReturnAsync(invoice.Id, D, "first", new[] { new ReturnService.Line(item, wh, 1, 100, 0.14m) });
        await rs.SalesReturnAsync(invoice.Id, D, "second", new[] { new ReturnService.Line(item, wh, 1, 100, 0.14m) });
        var again = await Assert.ThrowsAsync<DomainRuleException>(() =>
            rs.SalesReturnAsync(invoice.Id, D, "third", new[] { new ReturnService.Line(item, wh, 1, 100, 0.14m) }));
        Assert.Contains("left on invoice", again.Message);
        Assert.Equal(12m, Assert.Single(await new InventoryService(f.Factory, t).ValuationAsync()).Quantity);
    }

    [Fact]
    public async Task T4_draft_invoice_and_zero_quantity_are_refused()
    {
        var (f, t, admin, cust, item, wh) = await Setup(); await using var _ = f;
        var s = new SalesService(f.Factory, t);
        var draft = await s.CreateDraftAsync(cust, D, new[] { new InvoiceLineInput("a", 1, 100, 0, 0.14m) });
        var rs = new ReturnService(f.Factory, t);
        var ex = await Assert.ThrowsAsync<DomainRuleException>(() =>
            rs.SalesReturnAsync(draft.Id, D, "x", new[] { new ReturnService.Line(item, wh, 1, 100, 0.14m) }));
        Assert.Contains("Only posted invoices", ex.Message);
        var posted = await s.SubmitAsync(draft.Id, admin);
        var qty = await Assert.ThrowsAsync<DomainRuleException>(() =>
            rs.SalesReturnAsync(posted.Id, D, "x", new[] { new ReturnService.Line(item, wh, 0, 100, 0.14m) }));
        Assert.Contains("greater than zero", qty.Message);
    }
}

public class ReturnsUiTests : IAsyncLifetime
{
    private S2Fixture _f = null!; private WebApplicationFactory<Program> _app = null!; private Guid _t; private Guid _cust; private Guid _item; private Guid _wh;
    static readonly DateOnly D = new(2026, 12, 10);

    public async Task InitializeAsync()
    {
        _f = new S2Fixture(); (_t, _, _) = await _f.Company("acme");
        await using (var db = _f.Factory.Create(_t))
        {
            var viewer = await db.Roles.FirstAsync(r => r.Name == "Viewer");
            db.Users.Add(new AppUser { TenantId = _t, UserName = "viewer", Email = "v@x.com", RoleId = viewer.Id, PasswordHash = PasswordHasher.Hash("Viewer-pass-1") });
            await db.SaveChangesAsync();
        }
        _cust = (await new PartyService(_f.Factory, _t).AddAsync("Customer", "C1", "Cust", "123456789", 0, 30)).Party.Id;
        var items = new ItemService(_f.Factory, _t);
        var u = await items.AddUnitAsync("PC", "Piece");
        _item = (await items.AddItemAsync("I1", "صنف", "Item", u.Id, null)).Id;
        _wh = (await new InventoryService(_f.Factory, _t).AddWarehouseAsync("W1", "Main")).Id;
        await new InventoryService(_f.Factory, _t).ReceiveAsync(_item, _wh, D, 10, 50m);
        _app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:Default", _f.Db.ConnectionString));
    }
    public async Task DisposeAsync() { _app.Dispose(); await _f.DisposeAsync(); }

    private async Task<HttpClient> Login(string user, string pass)
    {
        var c = _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var r = await c.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string> { ["company"] = "acme", ["userName"] = user, ["password"] = pass }));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return c;
    }

    [Fact]
    public async Task Returns_screen_posts_a_sales_return_and_viewer_cannot()
    {
        Guid admin; await using (var db = _f.Factory.Create(_t)) admin = (await db.Users.FirstAsync(u => u.UserName == "admin")).Id;
        var s = new SalesService(_f.Factory, _t);
        var invoice = await s.SubmitAsync((await s.CreateDraftAsync(_cust, D, new[] { new InvoiceLineInput("a", 2, 100, 0, 0.14m) })).Id, admin);

        var a = await Login("admin", "Right-pass-1");
        Assert.Equal(HttpStatusCode.OK, (await a.GetAsync("/Finance/Returns")).StatusCode);

        var posted = await a.PostAsync("/Finance/SalesReturn", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["documentId"] = invoice.Id.ToString(), ["date"] = "2026-12-10", ["reason"] = "damaged box",
            ["itemId"] = _item.ToString(), ["warehouseId"] = _wh.ToString(), ["qty"] = "1", ["unitPrice"] = "100", ["taxRate"] = "0.14",
        }));
        Assert.Equal(HttpStatusCode.OK, posted.StatusCode);   // redirect followed
        var html = await posted.Content.ReadAsStringAsync();
        Assert.Contains("SR-00001", html);
        Assert.Contains("damaged box", html);
        Assert.Contains("114.00", html);
        Assert.Equal(11m, Assert.Single(await new InventoryService(_f.Factory, _t).ValuationAsync()).Quantity);

        var v = await Login("viewer", "Viewer-pass-1");
        var denied = await v.PostAsync("/Finance/SalesReturn", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["documentId"] = invoice.Id.ToString(), ["date"] = "2026-12-10", ["reason"] = "x",
            ["itemId"] = _item.ToString(), ["warehouseId"] = _wh.ToString(), ["qty"] = "1", ["unitPrice"] = "100", ["taxRate"] = "0.14",
        }));
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }
}
