using System.Net;
using LedgerHub.Domain.Identity;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Tests;

// LH-149 counter screen (T4, T5 in docs/stories/SPRINT-14-POS.md).
public class PosUiTests : IAsyncLifetime
{
    private S2Fixture _f = null!; private WebApplicationFactory<Program> _app = null!;
    private Guid _t, _cust, _item, _wh;

    public async Task InitializeAsync()
    {
        _f = new S2Fixture(); (_t, _, _) = await _f.Company("acme");
        var items = new ItemService(_f.Factory, _t);
        var u = await items.AddUnitAsync("PC", "Piece");
        _item = (await items.AddItemAsync("I1", "صنف", "Item", u.Id, null)).Id;
        var inv = new InventoryService(_f.Factory, _t);
        _wh = (await inv.AddWarehouseAsync("W1", "Main")).Id;
        await inv.ReceiveAsync(_item, _wh, new DateOnly(2026, 12, 10), 10, 100);
        _cust = (await new PartyService(_f.Factory, _t).AddAsync("Customer", "C1", "Cust", "123456789", 0, 30)).Party.Id;
        await using (var db = _f.Factory.Create(_t))
        {
            var viewer = await db.Roles.FirstAsync(r => r.Name == "Viewer");
            db.Users.Add(new AppUser { TenantId = _t, UserName = "viewer", Email = "v@x.com", RoleId = viewer.Id, PasswordHash = PasswordHasher.Hash("Viewer-pass-1") });
            await db.SaveChangesAsync();
        }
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

    // T4 the counter screen opens and takes a sale.
    [Fact]
    public async Task T4_counter_screen_opens_and_takes_a_sale()
    {
        var c = await Login("admin", "Right-pass-1");
        var page = await c.GetAsync("/Pos");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains("Counter sale", html);
        Assert.Contains("I1", html);

        var form = new List<KeyValuePair<string, string>>
        {
            new("customerId", _cust.ToString()), new("warehouseId", _wh.ToString()),
            new("date", "2026-12-10"), new("taxRate", "14"),
            new("itemId", _item.ToString()), new("qty", "2"), new("price", "150")
        };
        var r = await c.PostAsync("/Pos/Sell", new FormUrlEncodedContent(form));
        var body = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == HttpStatusCode.OK && body.Contains("posted for") && body.Contains("/Pos/Receipt/"), $"status={(int)r.StatusCode} after={body.Substring(Math.Max(0, body.IndexOf("alert-success")), 260)}");

        await using var db = _f.Factory.Create(_t);
        var inv = await db.SalesInvoices.SingleAsync();
        Assert.Equal("Posted", inv.Status);
        Assert.Equal(342.00m, inv.Total);
        var stock = await new InventoryService(_f.Factory, _t).ValuationAsync();
        Assert.Equal(8m, stock.Where(x => x.ItemCode == "I1").Sum(x => x.Quantity));
    }

    // T5 the counter needs finance.post to take a sale.
    [Fact]
    public async Task T5_counter_needs_finance_post()
    {
        var c = await Login("viewer", "Viewer-pass-1");
        var form = new List<KeyValuePair<string, string>>
        {
            new("customerId", _cust.ToString()), new("warehouseId", _wh.ToString()),
            new("date", "2026-12-10"), new("taxRate", "14"),
            new("itemId", _item.ToString()), new("qty", "1"), new("price", "150")
        };
        var r = await c.PostAsync("/Pos/Sell", new FormUrlEncodedContent(form));
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        await using var db = _f.Factory.Create(_t);
        Assert.Equal(0, await db.SalesInvoices.CountAsync());
    }

    // LH-152 T5 finishing a sale needs finance.post.
    [Fact]
    public async Task T5_finishing_a_sale_needs_finance_post()
    {
        var c = await Login("viewer", "Viewer-pass-1");
        var r = await c.PostAsync("/Pos/Finish", new FormUrlEncodedContent(new Dictionary<string, string>
            { ["invoiceId"] = Guid.NewGuid().ToString() }));
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    // LH-152 the counter shows the waiting list with the approval state.
    [Fact]
    public async Task T5b_the_counter_lists_sales_waiting_for_approval()
    {
        await using (var db = _f.Factory.Create(_t, asAppRole: false))
        {
            var pending = new LedgerHub.Domain.Ledger.SalesInvoice
            {
                TenantId = _t, Number = "INV-100020", CustomerId = _cust, Date = new DateOnly(2026, 12, 10),
                Status = "PendingApproval", Net = 300m, Tax = 42m, Total = 342m,
            };
            db.SalesInvoices.Add(pending);
            db.PosTickets.Add(new LedgerHub.Domain.Ledger.PosTicket
            {
                TenantId = _t, InvoiceId = pending.Id, WarehouseId = _wh, LinesJson = "[]",
            });
            await db.SaveChangesAsync();
        }
        var c = await Login("admin", "Right-pass-1");
        var html = await c.GetStringAsync("/Pos");
        Assert.Contains("Waiting for approval", html);
        Assert.Contains("INV-100020", html);
        Assert.Contains("342.00", html);
    }

    // LH-153 T1 the recent list orders by number, not by text.
    [Fact]
    public async Task T1_recent_list_orders_by_the_number_not_the_text()
    {
        var c = await Login("admin", "Right-pass-1");
        await using (var db = _f.Factory.Create(_t, asAppRole: false))
        {
            foreach (var (number, day) in new[] { ("INV-99999", 10), ("INV-100010", 10) })
                db.SalesInvoices.Add(new LedgerHub.Domain.Ledger.SalesInvoice
                {
                    TenantId = _t, Number = number, CustomerId = _cust, Date = new DateOnly(2026, 12, day),
                    Status = "Posted", Net = 87.72m, Tax = 12.28m, Total = 100m,
                });
            await db.SaveChangesAsync();
        }
        var html = await c.GetStringAsync("/Pos");
        var big = html.IndexOf("INV-100010", StringComparison.Ordinal);
        var small = html.IndexOf("INV-99999", StringComparison.Ordinal);
        Assert.True(big >= 0 && small >= 0, "both invoices should be listed");
        Assert.True(big < small, "INV-100010 should come before INV-99999");
    }

    // LH-153 T2 a number in another shape sorts last without breaking the page.
    [Fact]
    public async Task T2_an_odd_number_sorts_last()
    {
        var c = await Login("admin", "Right-pass-1");
        await using (var db = _f.Factory.Create(_t, asAppRole: false))
        {
            db.SalesInvoices.Add(new LedgerHub.Domain.Ledger.SalesInvoice
            {
                TenantId = _t, Number = "MANUAL", CustomerId = _cust, Date = new DateOnly(2026, 12, 11),
                Status = "Posted", Net = 43.86m, Tax = 6.14m, Total = 50m,
            });
            db.SalesInvoices.Add(new LedgerHub.Domain.Ledger.SalesInvoice
            {
                TenantId = _t, Number = "INV-100001", CustomerId = _cust, Date = new DateOnly(2026, 12, 11),
                Status = "Posted", Net = 43.86m, Tax = 6.14m, Total = 50m,
            });
            await db.SaveChangesAsync();
        }
        var page = await c.GetAsync("/Pos");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync();
        Assert.True(html.IndexOf("INV-100001", StringComparison.Ordinal) < html.IndexOf("MANUAL", StringComparison.Ordinal),
            "a numbered invoice should come before a hand-numbered one on the same day");
    }

    // LH-153 T3 the list is still ten, newest first.
    [Fact]
    public async Task T3_the_list_is_still_ten()
    {
        var c = await Login("admin", "Right-pass-1");
        await using (var db = _f.Factory.Create(_t, asAppRole: false))
        {
            for (var i = 1; i <= 12; i++)
                db.SalesInvoices.Add(new LedgerHub.Domain.Ledger.SalesInvoice
                {
                    TenantId = _t, Number = $"INV-1000{i:00}", CustomerId = _cust, Date = new DateOnly(2026, 12, 10),
                    Status = "Posted", Net = 8.77m, Tax = 1.23m, Total = 10m,
                });
            await db.SaveChangesAsync();
        }
        var html = await c.GetStringAsync("/Pos");
        var listed = System.Text.RegularExpressions.Regex.Matches(html, "/Pos/Receipt/[0-9a-f-]{36}").Count;
        Assert.Equal(10, listed);
        Assert.Contains("INV-100012", html);
        Assert.DoesNotContain("INV-100001", html);
    }

    // T6 the receipt shows the sale.
    [Fact]
    public async Task T6_receipt_shows_the_sale()
    {
        var sale = await new PosService(_f.Factory, _t).SellAsync(_cust, _wh, new DateOnly(2026, 12, 10), new[] { new PosLine(_item, 2, 150, 14) });
        var c = await Login("admin", "Right-pass-1");
        var page = await c.GetAsync("/Pos/Receipt/" + sale.InvoiceId);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains(sale.Number, html);
        Assert.Contains("C1 Cust", html);
        Assert.Contains("300.00", html);
        Assert.Contains("42.00", html);
        Assert.Contains("342.00", html);
    }

    // T7 an unknown receipt is not found.
    [Fact]
    public async Task T7_unknown_receipt_is_not_found()
    {
        var c = await Login("admin", "Right-pass-1");
        var page = await c.GetAsync("/Pos/Receipt/" + Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, page.StatusCode);
    }
}
