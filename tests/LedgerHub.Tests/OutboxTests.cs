using System.Net;
using LedgerHub.Domain.Workflow;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-141 outbound events: signed outbox, pull with a cursor, retry then dead-letter.
public class OutboxTests
{
    [Fact]
    public async Task T1_outbound_event_is_signed_with_the_shared_secret_and_unlinked_callers_get_401()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        var svc = new IntegrationService(f.Factory, FieldCrypto.FromEnvironment());
        var pair = await svc.PairAsync(await svc.CreatePairingCodeAsync(t), "ph-out");
        await svc.PublishAsync(t, "costcentre.upsert", new { code = "CC9", nameAr = "تسعة", nameEn = "Nine" });
        var page = await svc.OutboxAsync(pair.KeyId, pair.ApiKey, null);
        Assert.NotNull(page);
        var item = Assert.Single(page!);
        Assert.Equal("costcentre.upsert", item.Type);
        Assert.Contains("CC9", item.Payload);
        Assert.Equal(Sign.Hmac(pair.SigningSecret, item.Payload), item.Signature);
        Assert.Null(await svc.OutboxAsync("nope", "nope", null));
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:Default", f.Db.ConnectionString));
        var c = app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/v1/outbox")).StatusCode);
        using var ok = new HttpRequestMessage(HttpMethod.Get, "/api/v1/outbox");
        ok.Headers.Add("X-LedgerHub-Key-Id", pair.KeyId); ok.Headers.Add("X-LedgerHub-Key", pair.ApiKey);
        var r = await c.SendAsync(ok);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Contains("costcentre.upsert", await r.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task T2_cursor_paging_returns_each_event_once()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        var svc = new IntegrationService(f.Factory, FieldCrypto.FromEnvironment());
        var pair = await svc.PairAsync(await svc.CreatePairingCodeAsync(t), "ph-out");
        for (var i = 1; i <= 3; i++) await svc.PublishAsync(t, "costcentre.upsert", new { code = "CC" + i, nameAr = "ب", nameEn = "B" + i });
        var first = (await svc.OutboxAsync(pair.KeyId, pair.ApiKey, null, 2))!;
        Assert.Equal(2, first.Count);
        var second = (await svc.OutboxAsync(pair.KeyId, pair.ApiKey, first[^1].Cursor, 2))!;
        Assert.Single(second);
        var third = (await svc.OutboxAsync(pair.KeyId, pair.ApiKey, second[^1].Cursor, 2))!;
        Assert.Empty(third);
        var ids = first.Concat(second).Select(x => x.Id).ToList();
        Assert.Equal(3, ids.Distinct().Count());
    }

    [Fact]
    public async Task T3_closing_a_period_emits_period_closed()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        var svc = new IntegrationService(f.Factory, FieldCrypto.FromEnvironment());
        await svc.PairAsync(await svc.CreatePairingCodeAsync(t), "ph-out");
        await new LedgerService(f.Factory, t).ClosePeriodAsync(2026, 11);
        var q = new JobQueue(f.Factory, t);
        var handlers = new Dictionary<string, Func<Job, Task>> { ["outbox.publish"] = svc.OutboxPublishHandler(t) };
        for (var i = 0; i < 3; i++) await q.RunNextAsync(handlers);
        await using var db = f.Factory.Create(t);
        var ev = await db.OutboxEvents.AsNoTracking().FirstOrDefaultAsync(x => x.Type == "period.closed");
        Assert.NotNull(ev);
        Assert.Contains("\"month\":11", ev!.Payload.Replace(" ", ""));
    }

    [Fact]
    public async Task T4_event_without_a_link_retries_then_dead_letters()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        var svc = new IntegrationService(f.Factory, FieldCrypto.FromEnvironment());
        await svc.PairAsync(await svc.CreatePairingCodeAsync(t), "ph-out");
        await svc.PublishAsync(t, "costcentre.upsert", new { code = "CC1", nameAr = "ج", nameEn = "One" });
        await using (var plat = f.Factory.Create(null, asAppRole: false))
        {
            var link = await plat.IntegrationLinks.FirstAsync(l => l.LinkedTenantId == t && l.Active);
            link.Active = false; await plat.SaveChangesAsync();
        }
        var clock = DateTime.UtcNow;
        var q = new JobQueue(f.Factory, t, () => clock);
        var job = await q.EnqueueAsync("outbox.dispatch", Guid.NewGuid().ToString(), maxAttempts: 3);
        var handlers = new Dictionary<string, Func<Job, Task>> { ["outbox.dispatch"] = svc.OutboxDispatchHandler(t) };
        for (var i = 0; i < 10; i++) { await q.RunNextAsync(handlers); clock = clock.AddMinutes(10); }
        await using var db = f.Factory.Create(t);
        var stored = await db.Jobs.AsNoTracking().FirstAsync(j => j.Id == job.Id);
        Assert.Equal(JobStatus.DeadLetter, stored.Status);
        Assert.Contains("link", stored.LastError!);
    }
}
