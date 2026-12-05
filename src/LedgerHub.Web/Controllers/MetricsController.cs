using System.Diagnostics;
using System.Text;
using LedgerHub.Domain.Workflow;
using LedgerHub.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Web.Controllers;

/// <summary>
/// LH-093: Prometheus text metrics for the platform: jobs by state, outbox depth and companies by
/// subscription state. Platform operators only, because the counts are the whole platform's.
/// </summary>
[RequirePlatformOperator]
public class MetricsController : Controller
{
    private static readonly DateTime StartedUtc = DateTime.UtcNow;
    private readonly TenantDbFactory _f;

    public MetricsController(TenantDbFactory f) => _f = f;

    [HttpGet("/metrics")]
    public async Task<IActionResult> Index()
    {
        var sb = new StringBuilder();
        var pending = 0; var done = 0; var dead = 0; var outbox = 0; var outbox24 = 0;
        var since = DateTime.UtcNow.AddHours(-24);

        await using (var platform = _f.Create(null, asAppRole: false))
        {
            var tenants = await platform.Tenants.AsNoTracking().Select(t => new { t.Id, t.Status }).ToListAsync();
            foreach (var group in tenants.GroupBy(t => t.Status).OrderBy(g => g.Key.ToString()))
                sb.AppendLine($"ledgerhub_companies{{state=\"{group.Key}\"}} {group.Count()}");

            foreach (var t in tenants)
            {
                await using var db = _f.Create(t.Id);
                pending += await db.Jobs.CountAsync(j => j.Status == JobStatus.Pending);
                done += await db.Jobs.CountAsync(j => j.Status == JobStatus.Done);
                dead += await db.Jobs.CountAsync(j => j.Status == JobStatus.DeadLetter);
                outbox += await db.OutboxEvents.CountAsync();
                outbox24 += await db.OutboxEvents.CountAsync(e => e.CreatedUtc >= since);
            }
        }

        sb.Insert(0, "# HELP ledgerhub_companies Companies by subscription state.\n# TYPE ledgerhub_companies gauge\n");
        sb.AppendLine("# HELP ledgerhub_jobs Jobs by state across every company.\n# TYPE ledgerhub_jobs gauge");
        sb.AppendLine($"ledgerhub_jobs{{status=\"{JobStatus.Pending}\"}} {pending}");
        sb.AppendLine($"ledgerhub_jobs{{status=\"{JobStatus.Done}\"}} {done}");
        sb.AppendLine($"ledgerhub_jobs{{status=\"{JobStatus.DeadLetter}\"}} {dead}");
        sb.AppendLine("# HELP ledgerhub_outbox_events Outbox events kept, and those written in the last 24 hours.\n# TYPE ledgerhub_outbox_events gauge");
        sb.AppendLine($"ledgerhub_outbox_events{{window=\"all\"}} {outbox}");
        sb.AppendLine($"ledgerhub_outbox_events{{window=\"24h\"}} {outbox24}");
        sb.AppendLine("# HELP ledgerhub_uptime_seconds Seconds since the process started.\n# TYPE ledgerhub_uptime_seconds gauge");
        sb.AppendLine($"ledgerhub_uptime_seconds {(long)(DateTime.UtcNow - StartedUtc).TotalSeconds}");
        return Content(sb.ToString(), "text/plain; version=0.0.4; charset=utf-8");
    }
}
