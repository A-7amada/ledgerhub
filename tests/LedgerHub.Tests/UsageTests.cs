using System.Net;
using LedgerHub.Domain.Identity;
using LedgerHub.Domain.Ledger;
using LedgerHub.Domain.Master;
using LedgerHub.Domain.Platform;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-085 usage metering: the counters come from the rows a company actually wrote in the period.
[Collection("env")]
public class UsageTests
{
    [Fact]
    public async Task T1_usage_matches_events()
    {
        await using var f = new S2Fixture();
        var (t, admin, _) = await f.Company("acme");
        var now = DateTime.UtcNow;

        Guid customerId;
        await using (var db = f.Factory.Create(t))
        {
            var party = new Party { TenantId = t, Kind = "Customer", Code = "C-1", Name = "Alpha" };
            db.Parties.Add(party);
            customerId = party.Id;
            var today = DateOnly.FromDateTime(now);
            for (var i = 1; i <= 3; i++)
                db.SalesInvoices.Add(new SalesInvoice
                {
                    TenantId = t, Number = $"INV-{i}", CustomerId = customerId, Date = today,
                    Net = 100, Tax = 14, Total = 114
                });
            db.BillingInvoices.Add(new BillingInvoice
            {
                TenantId = t, Reference = "MAN-USAGE1", PlanCode = "LEDGER", Amount = 500m,
                Status = "Paid", CreatedUtc = now, SettledUtc = now
            });
            await db.SaveChangesAsync();
        }

        var gl = new LedgerService(f.Factory, t, admin);
        for (var i = 0; i < 2; i++)
            await gl.PostAsync(DateOnly.FromDateTime(now), "usage test",
                new[] { new PostingLine("1000", 10m, 0m), new PostingLine("4000", 0m, 10m) });

        var svc = new UsageService(f.Factory);
        await using var platform = f.Factory.Create(null, asAppRole: false);
        var tenant = await platform.Tenants.SingleAsync(x => x.Id == t);

        var (from, to) = UsageService.MonthOf(now);
        var usage = await svc.ForAsync(tenant, "LEDGER", from, to);
        Assert.Equal(3, usage.Invoices);
        Assert.Equal(2, usage.Journals);
        Assert.Equal(500m, usage.Invoiced);
        Assert.Equal(500m, usage.Paid);

        // the counters match the rows themselves
        await using var db2 = f.Factory.Create(t);
        Assert.Equal(await db2.SalesInvoices.CountAsync(), usage.Invoices);
        Assert.Equal(await db2.Journals.CountAsync(), usage.Journals);
        Assert.Equal(await db2.Users.CountAsync(), usage.Users);
        Assert.Equal(await db2.Employees.CountAsync(), usage.Employees);

        // a period before the activity counts nothing
        var old = await svc.ForAsync(tenant, "LEDGER",
            new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2020, 2, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal(0, old.Invoices);
        Assert.Equal(0, old.Journals);
        Assert.Equal(0m, old.Invoiced);
        Assert.Equal(0m, old.Paid);
    }
}

// LH-085 the platform billing view: every company, its usage for the period, and its money.
[Collection("env")]
public class BillingViewTests : IAsyncLifetime
{
    private S2Fixture _f = null!; private WebApplicationFactory<Program> _app = null!; private Guid _t;

    public async Task InitializeAsync()
    {
        _f = new S2Fixture();
        (_t, _, _) = await _f.Company("acme");
        await using (var db = _f.Factory.Create(_t))
        {
            var viewer = await db.Roles.FirstAsync(r => r.Name == "Viewer");
            db.Users.Add(new AppUser { TenantId = _t, UserName = "viewer", Email = "v@x.com", RoleId = viewer.Id, PasswordHash = PasswordHasher.Hash("Viewer-pass-1") });
            await db.SaveChangesAsync();
        }
        var plan = await new PlatformService(_f.Factory).AddPlanAsync("LEDGER", "Ledger", 1, 50);
        await using (var platform = _f.Factory.Create(null, asAppRole: false))
        {
            var tenant = await platform.Tenants.SingleAsync(x => x.Id == _t);
            tenant.PlanId = plan.Id;
            await platform.SaveChangesAsync();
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

    [Fact]
    public async Task T2_platform_billing_view_lists_every_company()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _app.CreateClient().GetAsync("/Console/Billing")).StatusCode);

        var c = await Login("admin", "Right-pass-1");
        var page = await c.GetStringAsync("/Console/Billing");
        Assert.Contains("Platform billing", page);
        Assert.Contains("acme", page);
        Assert.Contains("LEDGER", page);

        var v = await Login("viewer", "Viewer-pass-1");
        Assert.Equal(HttpStatusCode.Forbidden, (await v.GetAsync("/Console/Billing")).StatusCode);
    }
}
