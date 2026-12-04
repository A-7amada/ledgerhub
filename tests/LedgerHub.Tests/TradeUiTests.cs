using System.Net;
using LedgerHub.Domain.Identity;
using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-060 screen
public class TradeUiTests : IAsyncLifetime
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
        await new InventoryService(_f.Factory, _t).ReceiveAsync(_item, _wh, D, 10, 10m);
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

    private static FormUrlEncodedContent Form(params (string, string)[] kv)
        => new(kv.ToDictionary(x => x.Item1, x => x.Item2));

    [Fact]
    public async Task Quote_screen_drives_quote_order_delivery_and_invoice()
    {
        var a = await Login("admin", "Right-pass-1");
        Assert.Equal(HttpStatusCode.OK, (await a.GetAsync("/Trade")).StatusCode);

        var created = await a.PostAsync("/Trade/CreateQuote", Form(("customerId", _cust.ToString()), ("date", "2026-12-10"), ("validUntil", "2027-01-09"),
            ("itemId", _item.ToString()), ("warehouseId", _wh.ToString()), ("description", "Widget"), ("qty", "2"), ("unitPrice", "100"), ("taxPct", "14"), ("discountPct", "0")));
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var html = await created.Content.ReadAsStringAsync();
        Assert.Contains("QTN-00001", html);
        Assert.Contains("228.00", html);

        Guid quoteId; Guid admin;
        await using (var db = _f.Factory.Create(_t))
        {
            quoteId = (await db.Quotes.FirstAsync()).Id;
            admin = (await db.Users.FirstAsync(u => u.UserName == "admin")).Id;
        }
        await a.PostAsync("/Trade/SendQuote", Form(("id", quoteId.ToString())));
        var accepted = await a.PostAsync("/Trade/AcceptQuote", Form(("id", quoteId.ToString()), ("date", "2026-12-10")));
        Assert.Contains("Accepted", await accepted.Content.ReadAsStringAsync());
        var ordered = await a.PostAsync("/Trade/MakeOrder", Form(("id", quoteId.ToString()), ("warehouseId", _wh.ToString())));
        Assert.Contains("SO-00001", await ordered.Content.ReadAsStringAsync());

        Guid orderId; Guid lineId;
        await using (var db = _f.Factory.Create(_t))
        {
            orderId = (await db.SalesOrders.FirstAsync()).Id;
            lineId = (await db.SalesOrderLines.FirstAsync()).Id;
        }
        Assert.Equal(HttpStatusCode.OK, (await a.GetAsync($"/Trade/Order/{orderId}")).StatusCode);
        var confirmed = await a.PostAsync("/Trade/Confirm", Form(("orderId", orderId.ToString())));
        Assert.Contains("Confirmed", await confirmed.Content.ReadAsStringAsync());

        var delivered = await a.PostAsync("/Trade/Deliver", new FormUrlEncodedContent(new[]
        {
            new KeyValuePair<string, string>("orderId", orderId.ToString()), new("date", "2026-12-10"),
            new("lineId", lineId.ToString()), new("qty", "1"),
        }));
        Assert.Contains("DN-00001", await delivered.Content.ReadAsStringAsync());
        Assert.Equal(9m, Assert.Single(await new InventoryService(_f.Factory, _t).ValuationAsync()).Quantity);

        var invoiced = await a.PostAsync("/Trade/Invoice", Form(("orderId", orderId.ToString()), ("date", "2026-12-10")));
        var invHtml = await invoiced.Content.ReadAsStringAsync();
        Assert.Contains("INV-00001", invHtml);
        await using (var db = _f.Factory.Create(_t))
        {
            var inv = await db.SalesInvoices.FirstAsync();
            Assert.Equal(100m, inv.Net); Assert.Equal(14m, inv.Tax);
            Assert.Equal("PartiallyDelivered", (await db.SalesOrders.FirstAsync(x => x.Id == orderId)).Status);
        }

        var v = await Login("viewer", "Viewer-pass-1");
        Assert.Equal(HttpStatusCode.OK, (await v.GetAsync("/Trade")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await v.PostAsync("/Trade/CreateQuote", Form(("customerId", _cust.ToString()), ("date", "2026-12-10"), ("validUntil", "2027-01-09"),
            ("qty", "1"), ("unitPrice", "10"), ("taxPct", "14"), ("discountPct", "0")))).StatusCode);
    }
}
