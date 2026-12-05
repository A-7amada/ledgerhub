using LedgerHub.Domain.Audit;
using LedgerHub.Domain.Platform;
using LedgerHub.Domain.Tenancy;
using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Services;

/// <summary>
/// LH-081 trial and lifecycle: Trial, then PastDue when the trial ends, then Suspended after the grace days.
/// Archived keeps the data for the retention setting. Every length is a platform setting, not code.
/// </summary>
public class SubscriptionService
{
    private readonly TenantDbFactory _f;
    public SubscriptionService(TenantDbFactory f) => _f = f;

    public const string TrialDaysKey = "billing.trial_days";
    public const string GraceDaysKey = "billing.grace_days";
    public const string RetentionDaysKey = "retention.archived_days";
    public const string OperatorEmailsKey = "platform.operator.emails";

    public static readonly (string Key, string Value)[] Defaults =
    {
        (TrialDaysKey, "14"),
        (GraceDaysKey, "7"),
        (RetentionDaysKey, "90"),
        (OperatorEmailsKey, ""),
    };

    /// <summary>Seeds the defaults once. Operators come from configuration, so the console can be opened on a fresh deploy.</summary>
    public async Task EnsureDefaultsAsync(string? operatorEmails = null)
    {
        await using var db = _f.Create(null, asAppRole: false);
        var have = await db.PlatformSettings.Select(s => s.Key).ToListAsync();
        foreach (var (key, value) in Defaults)
            if (!have.Contains(key))
                db.PlatformSettings.Add(new PlatformSetting { Key = key, Value = value });
        await db.SaveChangesAsync();
        if (!string.IsNullOrWhiteSpace(operatorEmails) && await GetAsync(OperatorEmailsKey) != operatorEmails)
            await SetAsync(OperatorEmailsKey, operatorEmails!);
    }

    public async Task<string?> GetAsync(string key)
    {
        await using var db = _f.Create(null, asAppRole: false);
        return await db.PlatformSettings.AsNoTracking().Where(s => s.Key == key).Select(s => s.Value).FirstOrDefaultAsync();
    }

    public async Task SetAsync(string key, string value)
    {
        await using var db = _f.Create(null, asAppRole: false);
        var row = await db.PlatformSettings.FirstOrDefaultAsync(s => s.Key == key);
        if (row == null) db.PlatformSettings.Add(new PlatformSetting { Key = key, Value = value });
        else row.Value = value;
        await db.SaveChangesAsync();
    }

    public async Task<int> IntAsync(string key, int fallback)
        => int.TryParse(await GetAsync(key), out var v) && v >= 0 ? v : fallback;

    public async Task<int> TrialDaysAsync() => await IntAsync(TrialDaysKey, 14);
    public async Task<int> GraceDaysAsync() => await IntAsync(GraceDaysKey, 7);
    public async Task<int> RetentionDaysAsync() => await IntAsync(RetentionDaysKey, 90);

    /// <summary>True when the signed-in user's email is on the operator list.</summary>
    public async Task<bool> IsOperatorAsync(string? email)
    {
        if (string.IsNullOrWhiteSpace(email)) return false;
        var list = await GetAsync(OperatorEmailsKey) ?? "";
        return list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(e => string.Equals(e, email.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public record Subscription(TenantStatus Status, DateTime? TrialEndsUtc, DateTime? PastDueSinceUtc,
        DateTime? ArchivedUtc, int DaysLeft)
    {
        /// <summary>Suspended and archived companies read but do not write. A past-due company still works inside its grace days.</summary>
        public bool ReadOnly => Status is TenantStatus.Suspended or TenantStatus.Archived;
    }

    public async Task<Subscription> GetAsync(Guid tenantId, DateTime? now = null)
    {
        await using var db = _f.Create(null, asAppRole: false);
        var t = await db.Tenants.AsNoTracking().FirstAsync(x => x.Id == tenantId);
        var at = now ?? DateTime.UtcNow;
        var until = t.Status switch
        {
            TenantStatus.Trial => t.TrialEndsUtc,
            TenantStatus.PastDue => t.PastDueSinceUtc,
            _ => null,
        };
        var daysLeft = until == null ? 0 : Math.Max(0, (int)Math.Ceiling((until.Value - at).TotalDays));
        return new Subscription(t.Status, t.TrialEndsUtc, t.PastDueSinceUtc, t.ArchivedUtc, daysLeft);
    }

    public async Task<Subscription> StartTrialAsync(Guid tenantId, DateTime? now = null)
    {
        var at = now ?? DateTime.UtcNow;
        var days = await TrialDaysAsync();
        await TransitionAsync(tenantId, t =>
        {
            t.Status = TenantStatus.Trial;
            t.TrialEndsUtc = at.AddDays(days);
            t.PastDueSinceUtc = null;
            t.SuspensionReason = null;
        }, "tenant.trial.start", new { days, ends = at.AddDays(days) });
        return await GetAsync(tenantId, at);
    }

    public async Task ActivateAsync(Guid tenantId, DateTime? now = null)
    {
        await TransitionAsync(tenantId, t =>
        {
            t.Status = TenantStatus.Active;
            t.TrialEndsUtc = null;
            t.PastDueSinceUtc = null;
            t.SuspensionReason = null;
        }, "tenant.activate", new { at = now ?? DateTime.UtcNow });
    }

    public async Task MarkPastDueAsync(Guid tenantId, DateTime? now = null)
    {
        var at = now ?? DateTime.UtcNow;
        await TransitionAsync(tenantId, t =>
        {
            t.Status = TenantStatus.PastDue;
            t.PastDueSinceUtc ??= at;
        }, "tenant.pastdue", new { at });
    }

    public async Task SuspendAsync(Guid tenantId, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new ArgumentException("A reason is required.", nameof(reason));
        await TransitionAsync(tenantId, t =>
        {
            t.Status = TenantStatus.Suspended;
            t.SuspensionReason = reason.Trim();
        }, "tenant.suspend", new { reason });
    }

    public async Task ReactivateAsync(Guid tenantId) => await ActivateAsync(tenantId);

    /// <summary>
    /// LH-151: puts a company on a plan from the platform console. Signup used to be the only place a plan could be
    /// set, so a company that was created without one (or needs to change) had no route to entitlements.
    /// </summary>
    public async Task SetPlanAsync(Guid tenantId, Guid planId)
    {
        await TransitionAsync(tenantId, t => t.PlanId = planId, "tenant.plan", new { planId });
    }

    public async Task ArchiveAsync(Guid tenantId, DateTime? now = null)
    {
        var at = now ?? DateTime.UtcNow;
        await TransitionAsync(tenantId, t =>
        {
            t.Status = TenantStatus.Archived;
            t.ArchivedUtc = at;
        }, "tenant.archive", new { at });
    }

    public record Sweep(int PastDue, int Suspended, IReadOnlyList<string> PastRetention)
    {
        public int Changed => PastDue + Suspended;
    }

    /// <summary>
    /// Runs the clock: an ended trial goes past due, a past-due company past its grace days is suspended.
    /// Archived companies past the retention window are reported by short name, never deleted: this product has no delete.
    /// </summary>
    public async Task<Sweep> SweepAsync(DateTime? now = null)
    {
        var at = now ?? DateTime.UtcNow;
        var grace = await GraceDaysAsync();
        var retention = await RetentionDaysAsync();
        List<Tenant> tenants;
        await using (var db = _f.Create(null, asAppRole: false))
            tenants = await db.Tenants.AsNoTracking().ToListAsync();

        int pastDue = 0, suspended = 0;
        var pastRetention = new List<string>();
        foreach (var t in tenants)
        {
            if (t.Status == TenantStatus.Trial && t.TrialEndsUtc is { } end && end <= at)
            {
                var since = end;
                await TransitionAsync(t.Id, x =>
                {
                    x.Status = TenantStatus.PastDue;
                    x.PastDueSinceUtc = since;
                }, "tenant.trial.expire", new { trialEnded = end, grace });
                pastDue++;
            }
            else if (t.Status == TenantStatus.PastDue && t.PastDueSinceUtc is { } since && since.AddDays(grace) <= at)
            {
                await TransitionAsync(t.Id, x =>
                {
                    x.Status = TenantStatus.Suspended;
                    x.SuspensionReason = $"Unpaid {grace} days after the trial ended.";
                }, "tenant.pastdue.suspend", new { since, grace });
                suspended++;
            }

            if (t.Status == TenantStatus.Archived && t.ArchivedUtc is { } arch && arch.AddDays(retention) <= at)
                pastRetention.Add(t.ShortName);
        }
        return new Sweep(pastDue, suspended, pastRetention);
    }

    private async Task TransitionAsync(Guid tenantId, Action<Tenant> change, string action, object? after)
    {
        await using var db = _f.Create(tenantId, asAppRole: false);
        var t = await db.Tenants.FirstAsync(x => x.Id == tenantId);
        change(t);
        db.AuditEntries.Add(new AuditEntry
        {
            TenantId = tenantId, Action = action, Entity = "Tenant", EntityId = tenantId.ToString(),
            After = System.Text.Json.JsonSerializer.Serialize(after)
        });
        await db.SaveChangesAsync();
    }
}
