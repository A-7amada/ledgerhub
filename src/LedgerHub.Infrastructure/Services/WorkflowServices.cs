using System.Text.Json;
using LedgerHub.Domain.Audit;
using LedgerHub.Domain.Master;
using LedgerHub.Domain.Workflow;
using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Services;

public static class BusinessTime
{
    /// <summary>Elapsed whole hours between two instants, not counting Friday and Saturday (Egypt weekend).</summary>
    public static int Hours(DateTime from, DateTime to)
    {
        var n = 0;
        for (var t = from; t.AddHours(1) <= to; t = t.AddHours(1))
            if (t.DayOfWeek is not (DayOfWeek.Friday or DayOfWeek.Saturday)) n++;
        return n;
    }
}

/// <summary>LH-028 segregation of duties.</summary>
public class SodService : TenantService
{
    public SodService(TenantDbFactory f, Guid t, Guid? u = null) : base(f, t, u) { }

    public async Task<SodRule> AddRuleAsync(string a, string b, bool enabled = true)
    {
        await using var db = Db();
        var r = new SodRule { TenantId = TenantId, ActionA = a, ActionB = b, Enabled = enabled };
        db.SodRules.Add(r);
        await db.SaveChangesAsync();
        return r;
    }

    public async Task SetEnabledAsync(Guid ruleId, bool enabled)
    {
        await using var db = Db();
        (await db.SodRules.FirstAsync(x => x.Id == ruleId)).Enabled = enabled;
        await db.SaveChangesAsync();
    }

    public async Task RecordAsync(string docType, Guid docId, Guid userId, string action)
    {
        await using var db = Db();
        db.DocumentActions.Add(new DocumentAction { TenantId = TenantId, DocType = docType, DocId = docId, UserId = userId, Action = action });
        await db.SaveChangesAsync();
    }

    /// <summary>Throws when this user already did the paired action on the same document and the rule is on.</summary>
    public async Task CheckAsync(string docType, Guid docId, Guid userId, string action)
    {
        await using var db = Db();
        var rules = await db.SodRules.AsNoTracking().Where(r => r.Enabled && (r.ActionA == action || r.ActionB == action)).ToListAsync();
        var done = await db.DocumentActions.AsNoTracking().Where(x => x.DocType == docType && x.DocId == docId && x.UserId == userId)
            .Select(x => x.Action).ToListAsync();
        foreach (var r in rules)
        {
            var other = r.ActionA == action ? r.ActionB : r.ActionA;
            if (done.Contains(other))
                throw new DomainRuleException($"Segregation of duties: one user cannot both '{r.ActionA}' and '{r.ActionB}' the same document.");
        }
    }
}

/// <summary>LH-024 approval chains, LH-027 delegation, reminders and escalation.</summary>
public class ApprovalService : TenantService
{
    private readonly Func<DateTime> _now;
    public ApprovalService(TenantDbFactory f, Guid t, Guid? u = null, Func<DateTime>? now = null) : base(f, t, u)
        => _now = now ?? (() => DateTime.UtcNow);

    public async Task<ApprovalChain> AddChainAsync(string docType, decimal min, decimal? max, params (int Order, Guid? RoleId, Guid? UserId)[] steps)
    {
        await using var db = Db();
        var c = new ApprovalChain { TenantId = TenantId, DocType = docType, MinAmount = min, MaxAmount = max };
        db.ApprovalChains.Add(c);
        foreach (var s in steps)
            db.ApprovalSteps.Add(new ApprovalStep { TenantId = TenantId, ChainId = c.Id, Order = s.Order, RoleId = s.RoleId, UserId = s.UserId });
        await db.SaveChangesAsync();
        return c;
    }

    public async Task<ApprovalRequest?> SubmitAsync(string docType, Guid docId, decimal amount, Guid requesterId)
    {
        await using var db = Db();
        var chain = await db.ApprovalChains.AsNoTracking()
            .Where(c => c.DocType == docType && c.MinAmount <= amount && (c.MaxAmount == null || amount < c.MaxAmount))
            .OrderByDescending(c => c.MinAmount).FirstOrDefaultAsync();
        if (chain == null) return null; // no chain applies: no approval needed
        var first = await db.ApprovalSteps.Where(s => s.ChainId == chain.Id).MinAsync(s => s.Order);
        var r = new ApprovalRequest { TenantId = TenantId, DocType = docType, DocId = docId, Amount = amount, RequesterId = requesterId,
            ChainId = chain.Id, CurrentOrder = first, CreatedUtc = _now() };
        db.ApprovalRequests.Add(r);
        db.DocumentActions.Add(new DocumentAction { TenantId = TenantId, DocType = docType, DocId = docId, UserId = requesterId, Action = "create" });
        await db.SaveChangesAsync();
        await NotifyStepAsync(db, chain.Id, first, docType, amount);
        return r;
    }

    /// <summary>LH-071: tell the people who have to act on the first step that something is waiting.</summary>
    private async Task NotifyStepAsync(AppDbContext db, Guid chainId, int order, string docType, decimal amount)
    {
        var step = await db.ApprovalSteps.AsNoTracking().FirstOrDefaultAsync(s => s.ChainId == chainId && s.Order == order);
        if (step == null) return;
        var users = step.UserId != null
            ? await db.Users.Where(u => u.Id == step.UserId && u.IsActive).Select(u => u.Id).ToListAsync()
            : await db.Users.Where(u => u.IsActive && u.RoleId == step.RoleId).Select(u => u.Id).ToListAsync();
        var svc = new NotificationService(F, TenantId, UserId);
        foreach (var uid in users)
            await svc.NotifyAsync(uid, "approval.submitted", "/Approvals", docType, amount);
    }

    public async Task AddDelegationAsync(Guid from, Guid to, DateTime fromUtc, DateTime toUtc)
    {
        await using var db = Db();
        db.Delegations.Add(new Delegation { TenantId = TenantId, FromUserId = from, ToUserId = to, FromUtc = fromUtc, ToUtc = toUtc });
        await db.SaveChangesAsync();
    }

    private async Task<(ApprovalStep? step, Guid? onBehalf)> MatchStepAsync(AppDbContext db, ApprovalRequest r, Guid userId)
    {
        var now = _now();
        var acting = new List<(Guid user, Guid? behalf)> { (userId, null) };
        foreach (var d in await db.Delegations.AsNoTracking().Where(d => d.ToUserId == userId && d.FromUtc <= now && now <= d.ToUtc).ToListAsync())
            acting.Add((d.FromUserId, d.FromUserId));
        var done = await db.ApprovalActions.AsNoTracking().Where(a => a.RequestId == r.Id).Select(a => a.StepId).ToListAsync();
        var steps = await db.ApprovalSteps.AsNoTracking().Where(s => s.ChainId == r.ChainId && s.Order == r.CurrentOrder).ToListAsync();
        foreach (var s in steps.Where(s => !done.Contains(s.Id)))
            foreach (var (u, behalf) in acting)
            {
                var roleId = await db.Users.AsNoTracking().Where(x => x.Id == u).Select(x => x.RoleId).FirstOrDefaultAsync();
                if (s.UserId == u || (s.RoleId != null && s.RoleId == roleId) || (r.EscalatedToRoleId != null && r.EscalatedToRoleId == roleId))
                    return (s, behalf);
            }
        return (null, null);
    }

    /// <summary>Pending requests this user can act on now, including via delegation.</summary>
    public async Task<List<ApprovalRequest>> InboxAsync(Guid userId)
    {
        await using var db = Db();
        var res = new List<ApprovalRequest>();
        foreach (var r in await db.ApprovalRequests.AsNoTracking().Where(x => x.Status == ApprovalStatus.Pending && x.RequesterId != userId).ToListAsync())
            if ((await MatchStepAsync(db, r, userId)).step != null) res.Add(r);
        return res;
    }

    public async Task<ApprovalRequest> ApproveAsync(Guid requestId, Guid userId, SodService? sod = null)
    {
        await using var db = Db();
        var r = await db.ApprovalRequests.FirstAsync(x => x.Id == requestId);
        if (r.Status != ApprovalStatus.Pending) throw new DomainRuleException("This request is already closed.");
        if (r.RequesterId == userId) throw new DomainRuleException("You cannot approve your own request.");
        if (sod != null) await sod.CheckAsync(r.DocType, r.DocId, userId, "approve");
        var (step, behalf) = await MatchStepAsync(db, r, userId);
        if (step == null) throw new DomainRuleException("You are not an approver for the current step.");
        if (behalf == r.RequesterId) throw new DomainRuleException("You cannot approve your own request.");
        db.ApprovalActions.Add(new ApprovalAction { TenantId = TenantId, RequestId = r.Id, StepId = step.Id, UserId = userId,
            OnBehalfOfUserId = behalf, Decision = "Approve", AtUtc = _now() });
        db.DocumentActions.Add(new DocumentAction { TenantId = TenantId, DocType = r.DocType, DocId = r.DocId, UserId = userId, Action = "approve" });
        await db.SaveChangesAsync();
        var stepIds = await db.ApprovalSteps.Where(s => s.ChainId == r.ChainId && s.Order == r.CurrentOrder).Select(s => s.Id).ToListAsync();
        var approved = await db.ApprovalActions.Where(a => a.RequestId == r.Id && a.Decision == "Approve").Select(a => a.StepId).ToListAsync();
        if (stepIds.All(approved.Contains))
        {
            var next = await db.ApprovalSteps.Where(s => s.ChainId == r.ChainId && s.Order > r.CurrentOrder).Select(s => (int?)s.Order).MinAsync();
            if (next == null) r.Status = ApprovalStatus.Approved; else r.CurrentOrder = next.Value;
            db.AuditEntries.Add(new AuditEntry { TenantId = TenantId, UserId = userId, Action = next == null ? "approval.approved" : "approval.step.complete", Entity = "ApprovalRequest", EntityId = r.Id.ToString() });
            await db.SaveChangesAsync();
        }
        return r;
    }

    /// <summary>Reject needs a reason. The request returns to the requester (status Rejected) and the document can be edited and resubmitted.</summary>
    public async Task<ApprovalRequest> RejectAsync(Guid requestId, Guid userId, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainRuleException("A rejection reason is required.");
        await using var db = Db();
        var r = await db.ApprovalRequests.FirstAsync(x => x.Id == requestId);
        if (r.Status != ApprovalStatus.Pending) throw new DomainRuleException("This request is already closed.");
        if (r.RequesterId == userId) throw new DomainRuleException("You cannot act on your own request.");
        var (step, behalf) = await MatchStepAsync(db, r, userId);
        if (step == null) throw new DomainRuleException("You are not an approver for the current step.");
        db.ApprovalActions.Add(new ApprovalAction { TenantId = TenantId, RequestId = r.Id, StepId = step.Id, UserId = userId,
            OnBehalfOfUserId = behalf, Decision = "Reject", Reason = reason, AtUtc = _now() });
        r.Status = ApprovalStatus.Rejected;
        r.RejectReason = reason;
        db.AuditEntries.Add(new AuditEntry { TenantId = TenantId, UserId = userId, Action = "approval.rejected", Entity = "ApprovalRequest", EntityId = r.Id.ToString(), After = JsonSerializer.Serialize(new { reason }) });
        await db.SaveChangesAsync();
        return r;
    }

    private async Task<int> SettingAsync(AppDbContext db, string key, int dflt)
    {
        var v = await db.TenantSettings.AsNoTracking().Where(s => s.Key == key).Select(s => s.Value).FirstOrDefaultAsync();
        return int.TryParse(v, out var n) ? n : dflt;
    }

    /// <summary>Run from the job queue. Sends a reminder after the first limit (default 24 business hours) and escalates to the Admin role after the second (default 48).</summary>
    public async Task<(int reminded, int escalated)> ProcessRemindersAsync()
    {
        await using var db = Db();
        var remindH = await SettingAsync(db, "approval.reminder.hours", 24);
        var escH = await SettingAsync(db, "approval.escalation.hours", 48);
        var now = _now();
        int rem = 0, esc = 0;
        var adminRole = await db.Roles.AsNoTracking().Where(x => x.Name == "Admin").Select(x => (Guid?)x.Id).FirstOrDefaultAsync();
        foreach (var r in await db.ApprovalRequests.Where(x => x.Status == ApprovalStatus.Pending).ToListAsync())
        {
            var h = BusinessTime.Hours(r.CreatedUtc, now);
            if (h >= escH && r.EscalatedUtc == null)
            {
                r.EscalatedUtc = now; r.EscalatedToRoleId = adminRole; esc++;
                db.AuditEntries.Add(new AuditEntry { TenantId = TenantId, Action = "approval.escalated", Entity = "ApprovalRequest", EntityId = r.Id.ToString() });
            }
            else if (h >= remindH && r.ReminderSentUtc == null)
            {
                r.ReminderSentUtc = now; rem++;
                db.AuditEntries.Add(new AuditEntry { TenantId = TenantId, Action = "approval.reminder", Entity = "ApprovalRequest", EntityId = r.Id.ToString() });
            }
        }
        await db.SaveChangesAsync();
        return (rem, esc);
    }
}

/// <summary>LH-025 durable job queue with retry, backoff and dead-letter.</summary>
public class JobQueue : TenantService
{
    private readonly Func<DateTime> _now;
    private readonly Action<string> _log;
    public JobQueue(TenantDbFactory f, Guid t, Func<DateTime>? now = null, Action<string>? log = null) : base(f, t)
    { _now = now ?? (() => DateTime.UtcNow); _log = log ?? (_ => { }); }

    public static TimeSpan Backoff(int attempts) => TimeSpan.FromSeconds(30 * Math.Pow(2, attempts - 1));

    public async Task<Job> EnqueueAsync(string type, string payload = "{}", int maxAttempts = 5)
    {
        await using var db = Db();
        var j = new Job { TenantId = TenantId, Type = type, Payload = payload, MaxAttempts = maxAttempts, RunAfterUtc = _now(), CreatedUtc = _now() };
        db.Jobs.Add(j);
        await db.SaveChangesAsync();
        return j;
    }

    /// <summary>Runs one due job. Returns false when nothing is due.</summary>
    public async Task<bool> RunNextAsync(IReadOnlyDictionary<string, Func<Job, Task>> handlers)
    {
        await using var db = Db();
        var now = _now();
        var j = await db.Jobs.Where(x => x.Status == JobStatus.Pending && x.RunAfterUtc <= now).OrderBy(x => x.RunAfterUtc).FirstOrDefaultAsync();
        if (j == null) return false;
        j.Attempts++;
        try
        {
            if (!handlers.TryGetValue(j.Type, out var h)) throw new InvalidOperationException($"No handler for job type '{j.Type}'.");
            await h(j);
            j.Status = JobStatus.Done; j.LastError = null;
            _log($"job {j.Id} type={j.Type} correlation={j.CorrelationId} done attempt={j.Attempts}");
        }
        catch (Exception ex)
        {
            j.LastError = ex.Message;
            if (j.Attempts >= j.MaxAttempts) j.Status = JobStatus.DeadLetter; else j.RunAfterUtc = now + Backoff(j.Attempts);
            _log($"job {j.Id} type={j.Type} correlation={j.CorrelationId} failed attempt={j.Attempts} status={j.Status}: {ex.Message}");
        }
        await db.SaveChangesAsync();
        return true;
    }

    public async Task<List<Job>> DeadLettersAsync()
    {
        await using var db = Db();
        return await db.Jobs.AsNoTracking().Where(x => x.Status == JobStatus.DeadLetter).OrderBy(x => x.CreatedUtc).ToListAsync();
    }
}
