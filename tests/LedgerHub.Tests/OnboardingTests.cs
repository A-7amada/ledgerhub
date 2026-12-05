using System.Net;
using LedgerHub.Domain.Platform;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-083 onboarding wizard. T1 the wizard completes and seeds the company.
[Collection("env")]
public class OnboardingTests
{
    [Fact]
    public async Task T1_the_wizard_completes_and_seeds_the_company()
    {
        Environment.SetEnvironmentVariable("LEDGERHUB_WORKER", "0");
        try
        {
            await using var f = new SecurityFixture();
            var plan = await new PlatformService(f.Factory).AddPlanAsync("PEOPLE", "PeopleHub", 1, 50);
            await using (var plat = f.Factory.Create(null, asAppRole: false))
                (await plat.Plans.FirstAsync(p => p.Id == plan.Id)).Features = (int)PlanFeatures.All;
            await plat_save(f);

            using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:Default", f.Db.ConnectionString));
            var c = app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
            var page = await c.GetAsync("/Signup");
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);

            var post = await c.PostAsync("/Signup", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["name"] = "Nile Trading", ["shortName"] = "nile", ["email"] = "owner@nile.test",
                ["password"] = "Nile-pass-1", ["planId"] = plan.Id.ToString(),
                ["openingDate"] = "2026-12-01", ["opening"] = "1100,5000,0\n3000,0,5000",
            }));
            Assert.Equal(HttpStatusCode.Redirect, post.StatusCode);
            Assert.Contains("/Account/Login?company=nile", post.Headers.Location!.ToString());

            await using var plat2 = f.Factory.Create(null, asAppRole: false);
            var tenant = await plat2.Tenants.FirstAsync(t => t.ShortName == "nile");
            Assert.Equal(plan.Id, tenant.PlanId);
            await using var db = f.Factory.Create(tenant.Id);
            Assert.True(await db.Accounts.CountAsync() > 20);
            Assert.Equal(5000m, await db.JournalLines.SumAsync(l => l.Debit));
            Assert.Equal(5000m, await db.JournalLines.SumAsync(l => l.Credit));

            var login = app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
            Assert.Equal(HttpStatusCode.OK, (await login.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["company"] = "nile", ["userName"] = "admin", ["password"] = "Nile-pass-1",
            }))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await login.GetAsync("/Sales")).StatusCode);

            var dup = await c.PostAsync("/Signup", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["name"] = "Other", ["shortName"] = "nile", ["email"] = "x@y.test", ["password"] = "Other-pass-1",
            }));
            Assert.Equal(HttpStatusCode.OK, dup.StatusCode);
            Assert.Contains("already taken", await dup.Content.ReadAsStringAsync());
        }
        finally { Environment.SetEnvironmentVariable("LEDGERHUB_WORKER", null); }
    }

    private static async Task plat_save(SecurityFixture f)
    {
        await using var plat = f.Factory.Create(null, asAppRole: false);
        await plat.SaveChangesAsync();
    }
}
