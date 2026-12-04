using System.Net;
using System.Net.Http.Json;
using System.Text;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-130 / LH-131 over HTTP: pairing endpoint, signed webhook endpoint.
[Collection("env")]
public class WebhookEndpointTests
{
    private record Paired(string KeyId, string ApiKey, string SigningSecret);

    [Fact]
    public async Task Pair_then_signed_webhook_accepted_bad_signature_401_duplicate_ok()
    {
        var key = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        Environment.SetEnvironmentVariable("LEDGERHUB_DATA_KEY", key);
        Environment.SetEnvironmentVariable("LEDGERHUB_WORKER", "0");
        try
        {
            await using var f = new SecurityFixture();
            var t = await f.Platform.CreateCompanyAsync("Acme", "acme", "a@x.com", "Right-pass-1");
            var svc = new IntegrationService(f.Factory, FieldCrypto.FromEnvironment());
            var code = await svc.CreatePairingCodeAsync(t.Id);
            using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:Default", f.Db.ConnectionString));
            var c = app.CreateClient();
            Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsJsonAsync("/api/v1/pair", new { code = "nope", companyId = "x" })).StatusCode);
            var pr = await c.PostAsJsonAsync("/api/v1/pair", new { code, companyId = "ph-1" });
            Assert.Equal(HttpStatusCode.OK, pr.StatusCode);
            var p = (await pr.Content.ReadFromJsonAsync<Paired>(new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)))!;
            var body = "{\"id\":\"ev1\",\"type\":\"costcentre.upsert\",\"data\":{\"code\":\"Z\",\"nameAr\":\"ز\",\"nameEn\":\"Z\"}}";
            HttpRequestMessage Req(string sig) => new(HttpMethod.Post, "/api/v1/webhooks")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
                Headers = { { "X-LedgerHub-Key-Id", p.KeyId }, { "X-LedgerHub-Key", p.ApiKey }, { "X-LedgerHub-Signature", sig } }
            };
            Assert.Equal(HttpStatusCode.Unauthorized, (await c.SendAsync(Req("bad"))).StatusCode);
            Assert.Equal(HttpStatusCode.Accepted, (await c.SendAsync(Req(Sign.Hmac(p.SigningSecret, body)))).StatusCode);
            var dup = await c.SendAsync(Req(Sign.Hmac(p.SigningSecret, body)));
            Assert.Equal(HttpStatusCode.OK, dup.StatusCode);
        }
        finally { Environment.SetEnvironmentVariable("LEDGERHUB_DATA_KEY", TestEnv.DataKey); Environment.SetEnvironmentVariable("LEDGERHUB_WORKER", null); }
    }
}

[CollectionDefinition("env", DisableParallelization = true)]
public class EnvCollection { }
