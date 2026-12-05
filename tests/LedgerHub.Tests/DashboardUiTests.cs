using System.Net;
using LedgerHub.Domain.Identity;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-073: the role decides which dashboard cards exist.
[Collection("env")]
public class DashboardUiTests : IAsyncLifetime
{
    private S2Fixture _f = null!; private WebApplicationFactory<Program> _app = null!; private Guid _t;

    public async Task InitializeAsync()
    {
        _f = new S2Fixture();
        var (t, _, _) = await _f.Company("acme");
        _t = t;
        await using (var db = _f.Factory.Create(t))
        {
            var viewer = await db.Roles.FirstAsync(r => r.Name == "Viewer");
            var accountant = await db.Roles.FirstAsync(r => r.Name == "Accountant");
            db.Users.Add(new AppUser { TenantId = t, UserName = "viewer", Email = "v@x.com", RoleId = viewer.Id, PasswordHash = PasswordHasher.Hash("Viewer-pass-1") });
            db.Users.Add(new AppUser { TenantId = t, UserName = "acct", Email = "a@x.com", RoleId = accountant.Id, PasswordHash = PasswordHasher.Hash("Acct-pass-1") });
            await db.SaveChangesAsync();
        }
        await new SubscriptionService(_f.Factory).SetAsync(SubscriptionService.OperatorEmailsKey, "a@x.com");
        _app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:Default", _f.Db.ConnectionString));
    }

    public async Task DisposeAsync() { _app.Dispose(); await _f.DisposeAsync(); }

    private async Task<HttpClient> Login(string user, string password)
    {
        var c = _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        var r = await c.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
            { ["company"] = "acme", ["userName"] = user, ["password"] = password }));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return c;
    }

    [Fact]
    public async Task T3_the_page_stays_under_three_seconds_with_a_lot_of_rows()
    {
        // 500 posted invoices and 500 bills: enough that a per-row loop in a card would show up as seconds.
        await using (var db = _f.Factory.Create(_t))
        {
            for (var i = 0; i < 500; i++)
            {
                db.SalesInvoices.Add(new LedgerHub.Domain.Ledger.SalesInvoice
                { TenantId = _t, Number = $"INV-{i}", CustomerId = Guid.NewGuid(), Date = new DateOnly(2026, 3, 1),
                  Net = 100m, Tax = 14m, Total = 114m, Status = "Posted" });
                db.SupplierBills.Add(new LedgerHub.Domain.Ledger.SupplierBill
                { TenantId = _t, SupplierId = Guid.NewGuid(), SupplierInvoiceNo = $"B-{i}", Date = new DateOnly(2026, 3, 1),
                  Net = 50m, Vat = 7m, Withholding = 0m, Payable = 57m });
            }
            await db.SaveChangesAsync();
        }

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var admin = await Login("admin", "Right-pass-1");
        var page = await admin.GetStringAsync("/Dashboard?from=2026-01-01&to=2026-12-31");
        sw.Stop();
        Assert.Contains("Revenue", page);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3), $"the dashboard took {sw.Elapsed.TotalMilliseconds:N0} ms");
    }

    [Fact]
    public async Task T2_the_role_decides_the_cards()
    {
        // The admin holds every permission, so both sets of cards render.
        var admin = await Login("admin", "Right-pass-1");
        var adminPage = await admin.GetStringAsync("/Dashboard");
        Assert.Contains("Revenue", adminPage);
        Assert.Contains("Headcount", adminPage);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/Dashboard/Finance")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/Dashboard/People")).StatusCode);

        // A viewer holds finance.view only: money cards, no people cards, and the people route refuses them.
        var viewer = await Login("viewer", "Viewer-pass-1");
        var viewerPage = await viewer.GetStringAsync("/Dashboard");
        Assert.Contains("Revenue", viewerPage);
        Assert.DoesNotContain("Headcount", viewerPage);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync("/Dashboard/People")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync("/Dashboard/Finance")).StatusCode);

        // An accountant holds finance.view and finance.post but not hr.view.
        var acct = await Login("acct", "Acct-pass-1");
        Assert.Equal(HttpStatusCode.OK, (await acct.GetAsync("/Dashboard/Finance")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await acct.GetAsync("/Dashboard/People")).StatusCode);
    }
}
