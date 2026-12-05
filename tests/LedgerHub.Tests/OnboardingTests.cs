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

    private static HttpClient Client(WebApplicationFactory<Program> app) =>
        app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });

    private static FormUrlEncodedContent Form(params (string k, string v)[] pairs) =>
        new(pairs.ToDictionary(p => p.k, p => p.v));

    private static WebApplicationFactory<Program> App(SecurityFixture f) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:Default", f.Db.ConnectionString));

    // LH-151 T2: a bad opening line is found before anything is written.
    [Fact]
    public async Task T2_a_bad_opening_line_writes_nothing()
    {
        Environment.SetEnvironmentVariable("LEDGERHUB_WORKER", "0");
        try
        {
            await using var f = new SecurityFixture();
            using var app = App(f);
            var c = Client(app);

            var shape = await c.PostAsync("/Signup", Form(("name", "Bad Co"), ("shortName", "badco"),
                ("email", "bad@co.test"), ("password", "Bad-pass-1"), ("opening", "0")));
            Assert.Equal(HttpStatusCode.OK, shape.StatusCode);
            Assert.Contains("needs code, debit, credit", await shape.Content.ReadAsStringAsync());

            var amount = await c.PostAsync("/Signup", Form(("name", "Bad Co"), ("shortName", "badco"),
                ("email", "bad@co.test"), ("password", "Bad-pass-1"), ("opening", "1100,abc,0")));
            Assert.Equal(HttpStatusCode.OK, amount.StatusCode);
            Assert.Contains("not a number", await amount.Content.ReadAsStringAsync());

            await using var plat = f.Factory.Create(null, asAppRole: false);
            Assert.False(await plat.Tenants.AnyAsync(t => t.ShortName == "badco"));
            Assert.Equal(0, await plat.Users.CountAsync());
        }
        finally { Environment.SetEnvironmentVariable("LEDGERHUB_WORKER", null); }
    }

    // LH-151 T3: a short name already taken leaves the first company exactly as it was.
    [Fact]
    public async Task T3_a_taken_short_name_writes_nothing()
    {
        Environment.SetEnvironmentVariable("LEDGERHUB_WORKER", "0");
        try
        {
            await using var f = new SecurityFixture();
            using var app = App(f);
            var c = Client(app);
            var first = await c.PostAsync("/Signup", Form(("name", "Taken Co"), ("shortName", "takenc"),
                ("email", "one@takenc.test"), ("password", "Taken-pass-1")));
            Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);

            var dup = await c.PostAsync("/Signup", Form(("name", "Other"), ("shortName", "takenc"),
                ("email", "two@takenc.test"), ("password", "Other-pass-1")));
            Assert.Equal(HttpStatusCode.OK, dup.StatusCode);
            Assert.Contains("already taken", await dup.Content.ReadAsStringAsync());

            await using var plat = f.Factory.Create(null, asAppRole: false);
            Assert.Equal(1, await plat.Tenants.CountAsync(t => t.ShortName == "takenc"));
            Assert.Equal(1, await plat.Users.CountAsync(u => u.Email == "one@takenc.test"));
            Assert.False(await plat.Users.AnyAsync(u => u.Email == "two@takenc.test"));
        }
        finally { Environment.SetEnvironmentVariable("LEDGERHUB_WORKER", null); }
    }

    // LH-151 T4: a plan stays optional. No plan means no module restriction, which is the documented rule.
    [Fact]
    public async Task T4_a_signup_without_a_plan_is_allowed_and_unrestricted()
    {
        Environment.SetEnvironmentVariable("LEDGERHUB_WORKER", "0");
        try
        {
            await using var f = new SecurityFixture();
            using var app = App(f);
            var c = Client(app);
            var post = await c.PostAsync("/Signup", Form(("name", "No Plan Co"), ("shortName", "noplan"),
                ("email", "owner@noplan.test"), ("password", "Noplan-pass-1")));
            Assert.Equal(HttpStatusCode.Redirect, post.StatusCode);

            await using var plat = f.Factory.Create(null, asAppRole: false);
            var tenant = await plat.Tenants.FirstAsync(t => t.ShortName == "noplan");
            Assert.Null(tenant.PlanId);

            var login = Client(app);
            Assert.Equal(HttpStatusCode.OK, (await login.PostAsync("/Account/Login", Form(("company", "noplan"),
                ("userName", "admin"), ("password", "Noplan-pass-1")))).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await login.GetAsync("/Sales")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await login.GetAsync("/Payroll")).StatusCode);
        }
        finally { Environment.SetEnvironmentVariable("LEDGERHUB_WORKER", null); }
    }

    // LH-151 T5: the screen still works in both languages, with the plan list and the opening field.
    [Fact]
    public async Task T5_the_signup_screen_renders_in_english_and_arabic()
    {
        Environment.SetEnvironmentVariable("LEDGERHUB_WORKER", "0");
        try
        {
            await using var f = new SecurityFixture();
            await new PlatformService(f.Factory).AddPlanAsync("LEDGER", "LedgerHub", 1, 50);
            using var app = App(f);
            var c = Client(app);
            var en = await c.GetStringAsync("/Signup");
            Assert.Contains("name=\"planId\"", en);
            Assert.Contains("name=\"opening\"", en);
            Assert.Contains("LEDGER", en);

            var token = System.Text.RegularExpressions.Regex
                .Match(en, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
            var set = await c.PostAsync("/Home/SetLanguage", Form(("culture", "ar"), ("returnUrl", "/Signup"),
                ("__RequestVerificationToken", token)));
            Assert.Equal(HttpStatusCode.Redirect, set.StatusCode);
            var ar = System.Net.WebUtility.HtmlDecode(await c.GetStringAsync("/Signup"));
            Assert.Contains("الخطة", ar);
            Assert.Contains("اسم الشركة", ar);
        }
        finally { Environment.SetEnvironmentVariable("LEDGERHUB_WORKER", null); }
    }

    // LH-151 T6: a platform operator puts a company on a plan from the console; a company admin cannot.
    [Fact]
    public async Task T6_an_operator_sets_a_company_plan_from_the_console()
    {
        Environment.SetEnvironmentVariable("LEDGERHUB_WORKER", "0");
        try
        {
            await using var f = new SecurityFixture();
            var plan = await new PlatformService(f.Factory).AddPlanAsync("LEDGER", "LedgerHub", 1, 50);
            await new SubscriptionService(f.Factory).SetAsync(SubscriptionService.OperatorEmailsKey, "owner@setplan.test");
            using var app = App(f);
            var c = Client(app);
            Assert.Equal(HttpStatusCode.Redirect, (await c.PostAsync("/Signup", Form(("name", "Set Plan Co"),
                ("shortName", "setplan"), ("email", "owner@setplan.test"), ("password", "Setplan-pass-1")))).StatusCode);

            Guid tenantId;
            await using (var plat = f.Factory.Create(null, asAppRole: false))
                tenantId = (await plat.Tenants.FirstAsync(t => t.ShortName == "setplan")).Id;

            var op = Client(app);
            Assert.Equal(HttpStatusCode.OK, (await op.PostAsync("/Account/Login", Form(("company", "setplan"),
                ("userName", "admin"), ("password", "Setplan-pass-1")))).StatusCode);
            var page = await op.GetStringAsync("/Console");
            Assert.Contains("SetPlan", page);

            var save = await op.PostAsync("/Console/SetPlan", Form(("tenantId", tenantId.ToString()),
                ("planId", plan.Id.ToString())));
            Assert.Equal(HttpStatusCode.Redirect, save.StatusCode);

            await using (var plat = f.Factory.Create(null, asAppRole: false))
                Assert.Equal(plan.Id, (await plat.Tenants.FirstAsync(t => t.Id == tenantId)).PlanId);
            await using (var db = f.Factory.Create(tenantId))
                Assert.True(await db.AuditEntries.AnyAsync(a => a.Action == "tenant.plan"));
        }
        finally { Environment.SetEnvironmentVariable("LEDGERHUB_WORKER", null); }
    }

    private static async Task plat_save(SecurityFixture f)
    {
        await using var plat = f.Factory.Create(null, asAppRole: false);
        await plat.SaveChangesAsync();
    }
}
