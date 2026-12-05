using System.Net;
using System.Net.Http.Json;
using System.Text;
using LedgerHub.Domain.Platform;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-080 plans and entitlements. T1 a module is hidden and refused without the entitlement,
// T2 the bundle unlocks posting from PeopleHub.
[Collection("env")]
public class EntitlementTests
{
    private record Paired(string KeyId, string ApiKey, string SigningSecret);

    private static async Task<Guid> PlanAsync(SecurityFixture f, string code, PlanFeatures features)
    {
        var p = await new PlatformService(f.Factory).AddPlanAsync(code, code, 1, 50);
        await using var db = f.Factory.Create(null, asAppRole: false);
        var row = await db.Plans.FirstAsync(x => x.Id == p.Id);
        row.Features = (int)features;
        await db.SaveChangesAsync();
        return p.Id;
    }

    private static async Task SetPlanAsync(SecurityFixture f, Guid tenantId, Guid planId)
    {
        await using var db = f.Factory.Create(null, asAppRole: false);
        (await db.Tenants.FirstAsync(x => x.Id == tenantId)).PlanId = planId;
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task T1_a_module_is_hidden_and_refused_without_the_entitlement()
    {
        var f = new S2Fixture(); await using var _ = f;
        var (t, _, _) = await f.Company("acme");
        var ledgerOnly = await PlanAsync(f, "LEDGER", PlanFeatures.Ledger);
        await SetPlanAsync(f, t, ledgerOnly);

        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:Default", f.Db.ConnectionString));
        var c = app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["company"] = "acme", ["userName"] = "admin", ["password"] = "Right-pass-1",
        }))).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/Employees")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.GetAsync("/Portal")).StatusCode);
        var home = System.Net.WebUtility.HtmlDecode(await c.GetStringAsync("/"));
        Assert.DoesNotContain("href=\"/Employees\"", home);
        Assert.DoesNotContain("href=\"/Portal\"", home);
        Assert.Contains("href=\"/Sales\"", home);
        var admin = System.Net.WebUtility.HtmlDecode(await c.GetStringAsync("/Admin"));
        Assert.Contains("PeopleHub", admin);

        var all = await PlanAsync(f, "BUNDLE", PlanFeatures.All);
        await SetPlanAsync(f, t, all);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/Employees")).StatusCode);
        var home2 = System.Net.WebUtility.HtmlDecode(await c.GetStringAsync("/"));
        Assert.Contains("href=\"/Employees\"", home2);
    }

    [Fact]
    public async Task T2_the_bundle_unlocks_posting_from_peoplehub()
    {
        var key = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        Environment.SetEnvironmentVariable("LEDGERHUB_DATA_KEY", key);
        Environment.SetEnvironmentVariable("LEDGERHUB_WORKER", "0");
        try
        {
            await using var f = new SecurityFixture();
            var t = await f.Platform.CreateCompanyAsync("Acme", "acme", "a@x.com", "Right-pass-1");
            var ledgerOnly = await PlanAsync(f, "LEDGER", PlanFeatures.Ledger);
            await SetPlanAsync(f, t.Id, ledgerOnly);

            var svc = new IntegrationService(f.Factory, FieldCrypto.FromEnvironment());
            var code = await svc.CreatePairingCodeAsync(t.Id);
            using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:Default", f.Db.ConnectionString));
            var c = app.CreateClient();
            var pr = await c.PostAsJsonAsync("/api/v1/pair", new { code, companyId = "ph-1" });
            var p = (await pr.Content.ReadFromJsonAsync<Paired>(new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)))!;
            var body = "{\"id\":\"ev-ent-1\",\"type\":\"costcentre.upsert\",\"data\":{\"code\":\"Z\",\"nameAr\":\"ز\",\"nameEn\":\"Z\"}}";
            HttpRequestMessage Req() => new(HttpMethod.Post, "/api/v1/webhooks")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
                Headers = { { "X-LedgerHub-Key-Id", p.KeyId }, { "X-LedgerHub-Key", p.ApiKey }, { "X-LedgerHub-Signature", Sign.Hmac(p.SigningSecret, body) } }
            };
            Assert.Equal(HttpStatusCode.PaymentRequired, (await c.SendAsync(Req())).StatusCode);

            var bundle = await PlanAsync(f, "BUNDLE", PlanFeatures.All);
            await SetPlanAsync(f, t.Id, bundle);
            Assert.Equal(HttpStatusCode.Accepted, (await c.SendAsync(Req())).StatusCode);
        }
        finally { Environment.SetEnvironmentVariable("LEDGERHUB_DATA_KEY", TestEnv.DataKey); Environment.SetEnvironmentVariable("LEDGERHUB_WORKER", null); }
    }
}
