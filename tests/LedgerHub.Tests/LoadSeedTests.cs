using System.Net;
using LedgerHub.Domain.Identity;
using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-090 the load-test seeder: it writes real draft invoices for one company and only platform operators can run it.
[Collection("env")]
public class LoadSeedTests
{
    [Fact]
    public async Task T1_seeded_invoices_are_real_rows_and_need_a_customer()
    {
        await using var f = new S2Fixture();
        var (t, _, _) = await f.Company("acme");
        var svc = new LoadSeedService(f.Factory);

        var none = await Assert.ThrowsAsync<DomainRuleException>(() => svc.SeedInvoicesAsync(t, 10));
        Assert.Contains("no customer", none.Message);

        await using (var db = f.Factory.Create(t))
        {
            db.Parties.Add(new Party { TenantId = t, Kind = "Customer", Code = "C-1", Name = "Alpha" });
            await db.SaveChangesAsync();
        }

        Assert.Equal(500, await svc.SeedInvoicesAsync(t, 500));
        Assert.Equal(500, await svc.CountInvoicesAsync(t));
        await Assert.ThrowsAsync<DomainRuleException>(() => svc.SeedInvoicesAsync(t, 0));
    }
}

// LH-090 the same seeder through the console, and the pages a load run drives still answer.
[Collection("env")]
public class LoadSeedUiTests : IAsyncLifetime
{
    private S2Fixture _f = null!; private WebApplicationFactory<Program> _app = null!; private Guid _t;

    public async Task InitializeAsync()
    {
        _f = new S2Fixture();
        (_t, _, _) = await _f.Company("acme");
        await using (var db = _f.Factory.Create(_t))
        {
            db.Parties.Add(new Party { TenantId = _t, Kind = "Customer", Code = "C-1", Name = "Alpha" });
            var viewer = await db.Roles.FirstAsync(r => r.Name == "Viewer");
            db.Users.Add(new AppUser { TenantId = _t, UserName = "viewer", Email = "v@x.com", RoleId = viewer.Id, PasswordHash = PasswordHasher.Hash("Viewer-pass-1") });
            await db.SaveChangesAsync();
        }
        await new SubscriptionService(_f.Factory).SetAsync(SubscriptionService.OperatorEmailsKey, "a@x.com");
        _app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:Default", _f.Db.ConnectionString));
    }

    public async Task DisposeAsync() { _app.Dispose(); await _f.DisposeAsync(); }

    private async Task<HttpClient> Login(string user, string pass)
    {
        var c = _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        var r = await c.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string> { ["company"] = "acme", ["userName"] = user, ["password"] = pass }));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return c;
    }

    private static FormUrlEncodedContent Form(params (string k, string v)[] pairs)
        => new(pairs.Select(p => new KeyValuePair<string, string>(p.k, p.v)));

    [Fact]
    public async Task T1_operator_seeds_and_the_sales_page_lists_them()
    {
        var c = await Login("admin", "Right-pass-1");
        var seed = await c.PostAsync("/Console/SeedInvoices", Form(("tenantId", _t.ToString()), ("count", "250")));
        Assert.Equal(HttpStatusCode.Redirect, seed.StatusCode);

        await using (var db = _f.Factory.Create(_t))
            Assert.Equal(250, await db.SalesInvoices.CountAsync());

        var sales = await c.GetStringAsync("/Sales");
        Assert.Contains("LOAD-", sales);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/Finance/TrialBalance")).StatusCode);

        var v = await Login("viewer", "Viewer-pass-1");
        var denied = await v.PostAsync("/Console/SeedInvoices", Form(("tenantId", _t.ToString()), ("count", "10")));
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }
}
