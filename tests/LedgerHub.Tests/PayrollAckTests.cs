using System.Net;
using System.Text.Json;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-139 acks and reconciliation.
public class PayrollAckTests
{
    private static string Event(string runId, int version, params (string Component, decimal Amount)[] lines) =>
        JsonSerializer.Serialize(new
        {
            runId, period = "2026-12", calcVersion = version, currency = "EGP",
            lines = lines.Select(l => new { component = l.Component, amount = l.Amount }).ToArray()
        });

    private static async Task Post(S2Fixture f, Guid t, string json, string eventId)
    {
        using var d = JsonDocument.Parse(json);
        await new PayrollEventPoster(f.Factory, t).PostAsync(d.RootElement.Clone(), eventId);
    }

    [Fact]
    public async Task T1_replay_stores_one_ack()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        var json = Event("run-1", 1, ("basic", 1000m), ("netPayable", 1000m));
        await Post(f, t, json, "ev-1");
        await Post(f, t, json, "ev-1"); // replay of the same delivery
        await using var db = f.Factory.Create(t);
        Assert.Equal(1, await db.PayrollPostings.CountAsync());
        var ack = Assert.Single(await new PayrollReconciliationService(f.Factory, t).AcksAsync());
        Assert.Equal("ev-1", ack.EventId);
        Assert.Equal("run-1", ack.RunId);
        Assert.NotEqual(Guid.Empty, ack.JournalId);
        Assert.True(ack.AckedUtc > DateTime.UtcNow.AddMinutes(-5));
    }

    [Fact]
    public async Task T2_mismatch_is_flagged_red()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        // Each debit line is rounded by us (100.004 -> 100.00), so PeopleHub's declared total (300.012) is above what we posted (300.00).
        await Post(f, t, Event("run-red", 1, ("basic", 100.004m), ("allowances", 100.004m), ("overtime", 100.004m), ("netPayable", 300.004m)), "ev-red");
        var ack = Assert.Single(await new PayrollReconciliationService(f.Factory, t).AcksAsync());
        Assert.Equal(300.012m, ack.PeopleHubTotal);
        Assert.Equal(300.00m, ack.PostedTotal);
        Assert.Equal("red", ack.Status);
    }

    [Fact]
    public async Task T3_sample_run_reconciles_green()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        await Post(f, t, Event("run-green", 1, ("basic", 1000m), ("tax", 140m), ("netPayable", 860m)), "ev-green");
        var ack = Assert.Single(await new PayrollReconciliationService(f.Factory, t).AcksAsync());
        Assert.Equal("green", ack.Status);
        Assert.Equal(1000m, ack.PeopleHubTotal);
        Assert.Equal(1000m, ack.PostedTotal);
        Assert.Equal(860m, ack.NetPayable);
    }

    [Fact]
    public async Task T4_ack_endpoint_refuses_an_unlinked_caller_and_serves_a_linked_one()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:Default", f.Db.ConnectionString));
        var c = app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/v1/acks")).StatusCode);
        using (var bad = new HttpRequestMessage(HttpMethod.Get, "/api/v1/acks"))
        {
            bad.Headers.Add("X-LedgerHub-Key-Id", "nope"); bad.Headers.Add("X-LedgerHub-Key", "nope");
            Assert.Equal(HttpStatusCode.Unauthorized, (await c.SendAsync(bad)).StatusCode);
        }
        var svc = new IntegrationService(f.Factory, FieldCrypto.FromEnvironment());
        var pair = await svc.PairAsync(await svc.CreatePairingCodeAsync(t), "ph-acks");
        await Post(f, t, Event("run-http", 1, ("basic", 500m), ("netPayable", 500m)), "ev-http");
        using var ok = new HttpRequestMessage(HttpMethod.Get, "/api/v1/acks");
        ok.Headers.Add("X-LedgerHub-Key-Id", pair.KeyId); ok.Headers.Add("X-LedgerHub-Key", pair.ApiKey);
        var r = await c.SendAsync(ok);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var body = await r.Content.ReadAsStringAsync();
        Assert.Contains("run-http", body);
        Assert.Contains("\"status\":\"green\"", body);
        // The cursor skips what PeopleHub already has.
        using var later = new HttpRequestMessage(HttpMethod.Get, "/api/v1/acks?after=" + DateTime.UtcNow.AddMinutes(1).ToString("yyyy-MM-ddTHH:mm:ssZ"));
        later.Headers.Add("X-LedgerHub-Key-Id", pair.KeyId); later.Headers.Add("X-LedgerHub-Key", pair.ApiKey);
        var lr = await c.SendAsync(later);
        Assert.Equal(HttpStatusCode.OK, lr.StatusCode);
        Assert.DoesNotContain("run-http", await lr.Content.ReadAsStringAsync());
    }
}
