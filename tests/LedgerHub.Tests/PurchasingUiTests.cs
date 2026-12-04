using System.Net;
using LedgerHub.Domain.Identity;
using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-061 screen
public class PurchasingUiTests : IAsyncLifetime
{
    private S2Fixture _f = null!; private WebApplicationFactory<Program> _app = null!; private Guid _t; private Guid _sup; private Guid _item; private Guid _wh;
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
        _sup = (await new PartyService(_f.Factory, _t).AddAsync("Supplier", "S1", "Sup", "987654321", 0, 30)).Party.Id;
        var items = new ItemService(_f.Factory, _t);
        var u = await items.AddUnitAsync("PC", "Piece");
        _item = (await items.AddItemAsync("I1", "صنف", "Item", u.Id, null)).Id;
        _wh = (await new InventoryService(_f.Factory, _t).AddWarehouseAsync("W1", "Main")).Id;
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

    private static FormUrlEncodedContent Form(params (string, string)[] kv) => new(kv.ToDictionary(x => x.Item1, x => x.Item2));

    [Fact]
    public async Task Purchasing_screen_takes_a_request_to_a_receipt_and_a_matched_bill()
    {
        var a = await Login("admin", "Right-pass-1");
        Assert.Equal(HttpStatusCode.OK, (await a.GetAsync("/Purchasing")).StatusCode);

        var created = await a.PostAsync("/Purchasing/CreateRequest", Form(("date", "2026-12-10"), ("itemId", _item.ToString()),
            ("warehouseId", _wh.ToString()), ("description", "Widget"), ("qty", "10"), ("unitPrice", "50"), ("taxPct", "14")));
        Assert.Contains("PRQ-00001", await created.Content.ReadAsStringAsync());

        Guid reqId;
        await using (var db = _f.Factory.Create(_t)) reqId = (await db.PurchaseRequests.FirstAsync()).Id;
        var submitted = await a.PostAsync("/Purchasing/SubmitRequest", Form(("id", reqId.ToString())));
        Assert.Contains("Approved", await submitted.Content.ReadAsStringAsync());
        var ordered = await a.PostAsync("/Purchasing/MakeOrder", Form(("id", reqId.ToString()), ("supplierId", _sup.ToString())));
        Assert.Contains("PO-00001", await ordered.Content.ReadAsStringAsync());

        Guid orderId; Guid lineId;
        await using (var db = _f.Factory.Create(_t))
        {
            orderId = (await db.PurchaseOrders.FirstAsync()).Id;
            lineId = (await db.PurchaseOrderLines.FirstAsync()).Id;
        }
        Assert.Equal(HttpStatusCode.OK, (await a.GetAsync($"/Purchasing/Order/{orderId}")).StatusCode);
        await a.PostAsync("/Purchasing/Confirm", Form(("orderId", orderId.ToString())));
        var received = await a.PostAsync("/Purchasing/Receive", new FormUrlEncodedContent(new[]
        {
            new KeyValuePair<string, string>("orderId", orderId.ToString()), new("date", "2026-12-10"),
            new("lineId", lineId.ToString()), new("qty", "10"),
        }));
        Assert.Contains("GRN-00001", await received.Content.ReadAsStringAsync());
        Assert.Equal(10m, Assert.Single(await new InventoryService(_f.Factory, _t).ValuationAsync()).Quantity);

        var billed = await a.PostAsync("/Purchasing/Bill", Form(("orderId", orderId.ToString()), ("date", "2026-12-10"),
            ("supplierInvoiceNo", "SUP-1"), ("vatPct", "14"), ("withholdingPct", "0")));
        Assert.Contains("SUP-1", await billed.Content.ReadAsStringAsync());
        await using (var db = _f.Factory.Create(_t))
        {
            var bill = await db.SupplierBills.FirstAsync();
            Assert.Equal(500m, bill.Net); Assert.Equal("Matched", bill.MatchStatus);
            Assert.Equal("Closed", (await db.PurchaseOrders.FirstAsync(x => x.Id == orderId)).Status);
        }

        var v = await Login("viewer", "Viewer-pass-1");
        Assert.Equal(HttpStatusCode.OK, (await v.GetAsync("/Purchasing")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await v.PostAsync("/Purchasing/CreateRequest", Form(("date", "2026-12-10"),
            ("qty", "1"), ("unitPrice", "10"), ("taxPct", "14")))).StatusCode);
    }
}
