using LedgerHub.Domain.Workflow;
using LedgerHub.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-142 integration health counts.
public class IntegrationHealthTests
{
    [Fact]
    public async Task T1_counts_match_the_seeded_events()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        await using (var db = f.Factory.Create(t))
        {
            db.WebhookEvents.Add(new LedgerHub.Domain.Integration.WebhookEvent { TenantId = t, EventId = "e1", Type = "employee.upsert", Payload = "{}", ReceivedUtc = DateTime.UtcNow.AddMinutes(-5) });
            db.WebhookEvents.Add(new LedgerHub.Domain.Integration.WebhookEvent { TenantId = t, EventId = "e2", Type = "employee.upsert", Payload = "{}", ReceivedUtc = DateTime.UtcNow.AddMinutes(-4) });
            db.WebhookEvents.Add(new LedgerHub.Domain.Integration.WebhookEvent { TenantId = t, EventId = "e3", Type = "payroll.posted", Payload = "{}", ReceivedUtc = DateTime.UtcNow.AddMinutes(-3) });
            db.Jobs.Add(new Job { TenantId = t, Type = "webhook.process", Payload = "{}", Status = JobStatus.DeadLetter });
            await db.SaveChangesAsync();
        }
        var h = await new IntegrationHealthService(f.Factory, t).GetAsync();
        Assert.Equal(3, h.EventCount);
        Assert.Equal(2, h.ByType.First(x => x.Type == "employee.upsert").Count);
        Assert.Equal(1, h.ByType.First(x => x.Type == "payroll.posted").Count);
        Assert.Equal(1, h.DeadLetters);
        Assert.NotNull(h.LastEventUtc);
    }
}
