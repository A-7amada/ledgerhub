using LedgerHub.Domain.Workflow;
using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LedgerHub.Infrastructure.Services;

/// <summary>Runs due jobs for every tenant, and queues the approval reminder sweep about once an hour.</summary>
public class JobWorker : BackgroundService
{
    private readonly TenantDbFactory _f;
    private readonly IntegrationService _integration;
    private readonly ILogger<JobWorker> _log;
    private DateTime _lastSweep = DateTime.MinValue;
    public JobWorker(TenantDbFactory f, IntegrationService integration, ILogger<JobWorker> log) { _f = f; _integration = integration; _log = log; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await RunOnceAsync(ct); }
            catch (Exception ex) { _log.LogError(ex, "job worker pass failed"); }
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
        }
    }

    public async Task RunOnceAsync(CancellationToken ct = default)
    {
        List<Guid> tenants;
        await using (var plat = _f.Create(null, asAppRole: false))
            tenants = await plat.Tenants.AsNoTracking().Select(t => t.Id).ToListAsync(ct);
        var sweep = DateTime.UtcNow - _lastSweep > TimeSpan.FromHours(1);
        foreach (var t in tenants)
        {
            var q = new JobQueue(_f, t, null, m => _log.LogInformation("{Message}", m));
            if (sweep) await q.EnqueueAsync("approvals.reminders", "{}", 1);
            if (sweep) await q.EnqueueAsync("recurring.journals", "{}", 1);
            if (sweep) await new ReportBuilderService(_f, t).EnqueueDueAsync();
            var handlers = new Dictionary<string, Func<Job, Task>>
            {
                ["webhook.process"] = _integration.ProcessHandler(t),
                ["outbox.publish"] = _integration.OutboxPublishHandler(t),
                ["outbox.dispatch"] = _integration.OutboxDispatchHandler(t),
                ["approvals.reminders"] = async _ => await new ApprovalService(_f, t).ProcessRemindersAsync(),
                ["recurring.journals"] = async _ => await new RecurringJournalService(_f, t).GenerateDueAsync(DateOnly.FromDateTime(DateTime.UtcNow)),
                ["reports.scheduled"] = async j => { if (Guid.TryParse(j.Payload, out var id)) await new ReportBuilderService(_f, t).RunAsync(id); },
            };
            for (var i = 0; i < 20 && await q.RunNextAsync(handlers); i++) { }
        }
        if (sweep) _lastSweep = DateTime.UtcNow;
    }
}
