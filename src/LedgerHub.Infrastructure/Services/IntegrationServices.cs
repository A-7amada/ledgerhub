using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LedgerHub.Domain.Audit;
using LedgerHub.Domain.Integration;
using LedgerHub.Domain.Master;
using LedgerHub.Domain.Workforce;
using LedgerHub.Domain.Workflow;
using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Services;

public enum WebhookOutcome { Accepted, Duplicate, Unauthorized, BadSignature, BadPayload, NotEntitled }
public record PairingResult(string KeyId, string ApiKey, string SigningSecret);

public static class Sign
{
    public static string Hmac(string secret, string body) =>
        Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
    public static string Sha(string v) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(v))).ToLowerInvariant();
    public static string Random(int bytes) => Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
}

/// <summary>LH-130 pairing, LH-131 signed webhooks, LH-132 sync, LH-136 admin. See ADR-003.</summary>
public class IntegrationService
{
    private readonly TenantDbFactory _f;
    private readonly FieldCrypto _crypto;
    private readonly Func<DateTime> _now;
    public IntegrationService(TenantDbFactory f, FieldCrypto crypto, Func<DateTime>? now = null) { _f = f; _crypto = crypto; _now = now ?? (() => DateTime.UtcNow); }

    public async Task<string> CreatePairingCodeAsync(Guid tenantId)
    {
        var code = Sign.Random(9);
        await using var db = _f.Create(null, asAppRole: false);
        db.PairingCodes.Add(new PairingCode { LinkedTenantId = tenantId, CodeHash = Sign.Sha(code), ExpiresUtc = _now().AddHours(24) });
        await db.SaveChangesAsync();
        return code;
    }

    /// <summary>Called by the other product with the one-time code. Wrong, expired or used codes are rejected.</summary>
    public async Task<PairingResult> PairAsync(string code, string externalCompanyId)
    {
        await using var db = _f.Create(null, asAppRole: false);
        var h = Sign.Sha(code ?? "");
        var pc = await db.PairingCodes.FirstOrDefaultAsync(x => x.CodeHash == h);
        if (pc == null || pc.Used || pc.ExpiresUtc < _now()) throw new DomainRuleException("The pairing code is invalid, expired or already used.");
        pc.Used = true;
        var r = Mint(pc.LinkedTenantId, externalCompanyId, db);
        await db.SaveChangesAsync();
        await using var tdb = _f.Create(pc.LinkedTenantId, asAppRole: false);
        tdb.AuditEntries.Add(new AuditEntry { TenantId = pc.LinkedTenantId, Action = "integration.pair", Entity = "IntegrationLink", After = JsonSerializer.Serialize(new { externalCompanyId }) });
        await tdb.SaveChangesAsync();
        await new PayrollMappingService(_f, pc.LinkedTenantId).EnsureDefaultsAsync();
        return r;
    }

    private PairingResult Mint(Guid tenantId, string external, AppDbContext db)
    {
        var keyId = Sign.Random(9); var apiKey = Sign.Random(32); var secret = Sign.Random(32);
        db.IntegrationLinks.Add(new IntegrationLink { LinkedTenantId = tenantId, ExternalCompanyId = external, KeyId = keyId, ApiKeyHash = Sign.Sha(apiKey),
            SigningSecretEnc = _crypto.Encrypt(secret), LinkedUtc = _now() });
        return new PairingResult(keyId, apiKey, secret);
    }

    /// <summary>LH-136: new key and secret. The old pair stops working at once.</summary>
    public async Task<PairingResult> RotateKeyAsync(Guid tenantId)
    {
        await using var db = _f.Create(tenantId, asAppRole: false);
        var old = await db.IntegrationLinks.Where(l => l.LinkedTenantId == tenantId && l.Active).ToListAsync();
        if (old.Count == 0) throw new DomainRuleException("This company is not linked.");
        foreach (var l in old) l.Active = false;
        var r = Mint(tenantId, old[0].ExternalCompanyId, db);
        db.AuditEntries.Add(new AuditEntry { TenantId = tenantId, Action = "integration.rotate", Entity = "IntegrationLink" });
        await db.SaveChangesAsync();
        return r;
    }

    public async Task<(bool linked, DateTime? lastEventUtc, int deadLetters, int events)> StatusAsync(Guid tenantId)
    {
        await using var db = _f.Create(tenantId, asAppRole: true);
        await using var plat = _f.Create(null, asAppRole: false);
        var link = await plat.IntegrationLinks.AsNoTracking().Where(l => l.LinkedTenantId == tenantId && l.Active).FirstOrDefaultAsync();
        return (link != null, link?.LastEventUtc, await db.Jobs.CountAsync(j => j.Status == JobStatus.DeadLetter), await db.WebhookEvents.CountAsync());
    }

    /// <summary>LH-141: job handler that turns a queued outbound event into a signed row the other product can pull.</summary>
    public Func<Job, Task> OutboxPublishHandler(Guid tenantId) => async job =>
    {
        using var doc = JsonDocument.Parse(job.Payload);
        var root = doc.RootElement;
        await PublishAsync(tenantId, root.GetProperty("type").GetString()!, root.GetProperty("data").Clone());
    };

    /// <summary>LH-141: signs and stores an outbound event for PeopleHub to pull. Throws when the company is not linked.</summary>
    public async Task<OutboxEvent> PublishAsync(Guid tenantId, string type, object data)
    {
        await using var plat = _f.Create(null, asAppRole: false);
        var link = await plat.IntegrationLinks.AsNoTracking().FirstOrDefaultAsync(l => l.LinkedTenantId == tenantId && l.Active)
                   ?? throw new DomainRuleException("This company is not linked.");
        await using var db = _f.Create(tenantId);
        var body = JsonSerializer.Serialize(new { id = Guid.NewGuid().ToString("N"), type, data });
        // Keep the outbound stamps strictly increasing per company, so a pull cursor can never skip or repeat an event.
        var last = await db.OutboxEvents.OrderByDescending(x => x.CreatedUtc).Select(x => x.CreatedUtc).FirstOrDefaultAsync();
        var stamp = _now();
        if (last != default && stamp <= last) stamp = last.AddTicks(1);
        var ev = new OutboxEvent { TenantId = tenantId, Type = type, Payload = body, Signature = Sign.Hmac(_crypto.Decrypt(link.SigningSecretEnc), body), CreatedUtc = stamp };
        db.OutboxEvents.Add(ev);
        await db.SaveChangesAsync();
        await new JobQueue(_f, tenantId, _now).EnqueueAsync("outbox.dispatch", ev.Id.ToString(), maxAttempts: 3);
        return ev;
    }

    /// <summary>Job handler: a queued outbound event is only handed out while the link exists. A broken one retries and then dead-letters.</summary>
    public Func<Job, Task> OutboxDispatchHandler(Guid tenantId) => async job =>
    {
        await using var plat = _f.Create(null, asAppRole: false);
        _ = await plat.IntegrationLinks.AsNoTracking().FirstOrDefaultAsync(l => l.LinkedTenantId == tenantId && l.Active)
            ?? throw new InvalidOperationException("No active PeopleHub link, so outbound events cannot be handed out.");
        await using var db = _f.Create(tenantId);
        var id = Guid.Parse(job.Payload);
        var ev = await db.OutboxEvents.FirstOrDefaultAsync(x => x.Id == id) ?? throw new InvalidOperationException($"Outbound event {id} is gone.");
        db.AuditEntries.Add(new AuditEntry { TenantId = tenantId, Action = "outbox.ready", Entity = "OutboxEvent", EntityId = ev.Id.ToString(), After = JsonSerializer.Serialize(new { type = ev.Type }) });
        await db.SaveChangesAsync();
    };

    public record OutboxItem(string Id, string Type, string Payload, string Signature, DateTime CreatedUtc, string Cursor);

    /// <summary>LH-141: PeopleHub pulls signed outbound events with its key, one page at a time. Null means the caller is not a linked company.</summary>
    public async Task<List<OutboxItem>?> OutboxAsync(string keyId, string apiKey, string? after, int limit = 100)
    {
        await using var plat = _f.Create(null, asAppRole: false);
        var auth = await AuthenticateAsync(plat, keyId, apiKey);
        if (auth == null) return null;
        var tenant = auth.Value.link.LinkedTenantId;
        var afterUtc = DateTime.MinValue;
        if (!string.IsNullOrEmpty(after) && long.TryParse(after, out var ticks)) afterUtc = new DateTime(ticks, DateTimeKind.Utc);
        await using var db = _f.Create(tenant);
        var rows = await db.OutboxEvents.AsNoTracking().Where(x => x.CreatedUtc > afterUtc)
            .OrderBy(x => x.CreatedUtc).Take(Math.Clamp(limit, 1, 500)).ToListAsync();
        db.AuditEntries.Add(new AuditEntry { TenantId = tenant, Action = "outbox.pull", Entity = "OutboxEvent", After = JsonSerializer.Serialize(new { count = rows.Count, after = afterUtc }) });
        await db.SaveChangesAsync();
        // Sign with the key of the link that is pulling, so a company with more than one active link still gets a signature it can verify.
        var secret = auth.Value.secret;
        return rows.Select(r => new OutboxItem(r.Id.ToString("N"), r.Type, r.Payload, Sign.Hmac(secret, r.Payload), r.CreatedUtc, r.CreatedUtc.Ticks.ToString())).ToList();
    }

    /// <summary>LH-139: PeopleHub pulls its acks with the same key it sends events with. Null means the caller is not a linked company.</summary>
    public async Task<List<PayrollAckDto>?> AcksAsync(string keyId, string apiKey, DateTime? afterUtc)
    {
        await using var plat = _f.Create(null, asAppRole: false);
        var auth = await AuthenticateAsync(plat, keyId, apiKey);
        if (auth == null) return null;
        return await new PayrollReconciliationService(_f, auth.Value.link.LinkedTenantId).AcksAsync(afterUtc);
    }

    private async Task<(IntegrationLink link, string secret)?> AuthenticateAsync(AppDbContext plat, string keyId, string apiKey)
    {
        var link = await plat.IntegrationLinks.FirstOrDefaultAsync(l => l.KeyId == keyId && l.Active);
        if (link == null || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(link.ApiKeyHash), Encoding.UTF8.GetBytes(Sign.Sha(apiKey ?? "")))) return null;
        return (link, _crypto.Decrypt(link.SigningSecretEnc));
    }

    /// <summary>Verifies key and HMAC, ignores duplicate event ids, stores the event and queues it for processing.</summary>
    public async Task<WebhookOutcome> ReceiveAsync(string keyId, string apiKey, string signature, string body)
    {
        await using var plat = _f.Create(null, asAppRole: false);
        var auth = await AuthenticateAsync(plat, keyId, apiKey);
        if (auth == null) return WebhookOutcome.Unauthorized;
        var (link, secret) = auth.Value;
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Sign.Hmac(secret, body)), Encoding.UTF8.GetBytes((signature ?? "").ToLowerInvariant())))
            return WebhookOutcome.BadSignature;
        string eventId, type;
        try { using var d = JsonDocument.Parse(body); eventId = d.RootElement.GetProperty("id").GetString()!; type = d.RootElement.GetProperty("type").GetString()!; }
        catch { return WebhookOutcome.BadPayload; }
        // LH-080: posting from PeopleHub is a bundle feature; a company on a plan without it is refused.
        if (!await new EntitlementService(_f, link.LinkedTenantId).HasAsync(LedgerHub.Domain.Platform.PlanFeatures.Integration))
            return WebhookOutcome.NotEntitled;
        await using var db = _f.Create(link.LinkedTenantId);
        if (await db.WebhookEvents.AnyAsync(e => e.EventId == eventId)) return WebhookOutcome.Duplicate;
        var ev = new WebhookEvent { TenantId = link.LinkedTenantId, EventId = eventId, Type = type, Payload = body, ReceivedUtc = _now() };
        db.WebhookEvents.Add(ev);
        await db.SaveChangesAsync();
        link.LastEventUtc = _now();
        await plat.SaveChangesAsync();
        await new JobQueue(_f, link.LinkedTenantId, _now).EnqueueAsync("webhook.process", ev.Id.ToString(), maxAttempts: 3);
        return WebhookOutcome.Accepted;
    }

    /// <summary>Job handler. Unknown or malformed events throw, so they retry and then reach the dead-letter list.</summary>
    public Func<Job, Task> ProcessHandler(Guid tenantId) => async job =>
    {
        await using var db = _f.Create(tenantId);
        var evId = Guid.Parse(job.Payload);
        var ev = await db.WebhookEvents.AsNoTracking().FirstAsync(e => e.Id == evId);
        using var doc = JsonDocument.Parse(ev.Payload);
        var data = doc.RootElement.GetProperty("data");
        string S(string n) => data.GetProperty(n).GetString()!;
        switch (ev.Type)
        {
            case "employee.upsert":
            {
                var ext = S("externalId");
                var e = await db.Employees.FirstOrDefaultAsync(x => x.ExternalId == ext);
                if (e == null) { e = new Employee { TenantId = tenantId, ExternalId = ext, ReadOnly = true }; db.Employees.Add(e); }
                e.Code = S("code"); e.NameAr = S("nameAr"); e.NameEn = S("nameEn");
                e.HireDate = DateOnly.Parse(S("hireDate")); e.BasicSalary = data.GetProperty("basicSalary").GetDecimal();
                if (data.TryGetProperty("costCentreCode", out var ccc) && ccc.GetString() is { } code && await db.CostCentres.FirstOrDefaultAsync(c => c.Code == code) is { } cc)
                {
                    await db.SaveChangesAsync();
                    if (!await db.EmployeeAssignments.AnyAsync(a => a.EmployeeId == e.Id && a.CostCentreId == cc.Id && a.ToDate == null))
                    {
                        foreach (var o in await db.EmployeeAssignments.Where(a => a.EmployeeId == e.Id && a.ToDate == null).ToListAsync()) o.ToDate = e.HireDate;
                        db.EmployeeAssignments.Add(new EmployeeAssignment { TenantId = tenantId, EmployeeId = e.Id, CostCentreId = cc.Id, FromDate = e.HireDate });
                    }
                }
                break;
            }
            case "employee.terminate":
            {
                var ext = S("externalId");
                var e = await db.Employees.FirstAsync(x => x.ExternalId == ext);
                e.TerminationDate = DateOnly.Parse(S("date"));
                break;
            }
            case "costcentre.upsert":
            {
                var code = S("code");
                var c = await db.CostCentres.FirstOrDefaultAsync(x => x.Code == code);
                if (c == null) { c = new Domain.Tenancy.CostCentre { TenantId = tenantId, Code = code }; db.CostCentres.Add(c); }
                c.NameAr = S("nameAr"); c.NameEn = S("nameEn");
                break;
            }
            case "payroll.posted":
            {
                await new PayrollEventPoster(_f, tenantId).PostAsync(data, ev.EventId);
                return;
            }
            case "advance.approved":
            case "loan.approved":
            case "expense.approved":
            {
                await new EmployeeMoneyEventPoster(_f, tenantId).PostAsync(ev.Type, data);
                return;
            }
            default: throw new InvalidOperationException($"Unknown event type '{ev.Type}'.");
        }
        await db.SaveChangesAsync();
    };

    /// <summary>Cost centres flow back: a signed outbox event the other product can pull.</summary>
    public async Task<OutboxEvent> PublishCostCentreAsync(Guid tenantId, Guid costCentreId)
    {
        await using var plat = _f.Create(null, asAppRole: false);
        var link = await plat.IntegrationLinks.AsNoTracking().FirstOrDefaultAsync(l => l.LinkedTenantId == tenantId && l.Active)
                   ?? throw new DomainRuleException("This company is not linked.");
        await using var db = _f.Create(tenantId);
        var c = await db.CostCentres.AsNoTracking().FirstAsync(x => x.Id == costCentreId);
        var body = JsonSerializer.Serialize(new { id = Guid.NewGuid().ToString("N"), type = "costcentre.upsert", data = new { code = c.Code, nameAr = c.NameAr, nameEn = c.NameEn } });
        var ev = new OutboxEvent { TenantId = tenantId, Type = "costcentre.upsert", Payload = body, Signature = Sign.Hmac(_crypto.Decrypt(link.SigningSecretEnc), body), CreatedUtc = _now() };
        db.OutboxEvents.Add(ev);
        await db.SaveChangesAsync();
        return ev;
    }
}


/// <summary>LH-137: turns a payroll.posted event from PeopleHub into one balanced journal. Components map to accounts through settings (payroll.map.COMPONENT, defaults below).</summary>
public class PayrollEventPoster : TenantService
{
    /// <summary>component -> (default account, side). Debit side is expense, credit side is liability or receivable reduction.</summary>
    public static readonly Dictionary<string, (string Account, bool Debit)> Components = new()
    {
        ["basic"] = ("5000", true), ["allowances"] = ("5000", true), ["overtime"] = ("5000", true), ["employerInsurance"] = ("5000", true),
        ["employerInsuranceDue"] = ("2110", false), ["employeeInsurance"] = ("2110", false), ["tax"] = ("2120", false),
        ["advances"] = ("1300", false), ["loans"] = ("1300", false), ["netPayable"] = ("2100", false),
    };

    public PayrollEventPoster(TenantDbFactory f, Guid t) : base(f, t) { }

    public async Task PostAsync(System.Text.Json.JsonElement data, string eventId = "")
    {
        var runId = data.GetProperty("runId").GetString()!;
        var period = data.GetProperty("period").GetString()!; // yyyy-MM
        var version = data.GetProperty("calcVersion").GetInt32();
        var date = DateOnly.ParseExact(period + "-01", "yyyy-MM-dd").AddMonths(1).AddDays(-1);
        await using var db = Db();
        if (await db.PayrollPostings.AnyAsync(x => x.RunId == runId && x.CalcVersion == version)) return; // replay
        var latest = await db.PayrollPostings.Where(x => x.RunId == runId && !x.Superseded).OrderByDescending(x => x.CalcVersion).FirstOrDefaultAsync();
        if (latest != null && latest.CalcVersion > version) throw new DomainRuleException($"Run {runId} already has a newer calculation version ({latest.CalcVersion}).");
        var map = await db.TenantSettings.AsNoTracking().Where(x => x.Key.StartsWith("payroll.map.")).ToDictionaryAsync(x => x.Key.Substring("payroll.map.".Length), x => x.Value);
        var centres = await db.CostCentres.AsNoTracking().ToDictionaryAsync(c => c.Code, c => c.Id);
        var accountCodes = (await db.Accounts.AsNoTracking().Select(a => a.Code).ToListAsync()).ToHashSet();
        var gl = new LedgerService(F, TenantId);
        var lines = new List<PostingLine>(); decimal net = 0, peopleHubTotal = 0;
        foreach (var l in data.GetProperty("lines").EnumerateArray())
        {
            var comp = l.GetProperty("component").GetString()!;
            if (!Components.TryGetValue(comp, out var def)) throw new DomainRuleException($"Payroll component '{comp}' is not mapped.");
            var amount = l.GetProperty("amount").GetDecimal();
            if (amount == 0) continue;
            if (amount < 0) throw new DomainRuleException($"Component '{comp}' has a negative amount.");
            Guid? cc = l.TryGetProperty("costCentreCode", out var c) && c.GetString() is { } code && centres.TryGetValue(code, out var id) ? id : null;
            var acct = map.TryGetValue(comp, out var m) ? m : def.Account;
            if (!accountCodes.Contains(acct)) throw new DomainRuleException($"Payroll component '{comp}' is mapped to account '{acct}', which does not exist in this company's chart.");
            if (def.Debit) peopleHubTotal += amount; // LH-139: PeopleHub's own debit total, before our per-line rounding
            lines.Add(def.Debit ? new PostingLine(acct, Money.Round(amount), 0, cc) : new PostingLine(acct, 0, Money.Round(amount), cc));
            if (comp == "netPayable") net += amount;
        }
        if (latest != null) { await gl.ReverseAsync(latest.JournalId, date, $"payroll {runId} v{latest.CalcVersion} corrected"); }
        var j = await gl.PostAsync(date, $"PeopleHub payroll {period} run {runId} v{version}", lines, "peoplehub_payroll", null);
        await using var db2 = Db();
        if (latest != null) { var old = await db2.PayrollPostings.FirstAsync(x => x.Id == latest.Id); old.Superseded = true; }
        db2.PayrollPostings.Add(new PayrollPosting { TenantId = TenantId, RunId = runId, CalcVersion = version, Period = period, JournalId = j.Id, NetPayable = net, TotalDebit = lines.Sum(x => x.Debit), EventId = eventId, PeopleHubTotal = peopleHubTotal, PostedUtc = DateTime.UtcNow });
        await db2.SaveChangesAsync();
    }
}


/// <summary>LH-138: per-company mapping of PeopleHub payroll components to chart accounts. Stored as settings payroll.map.COMPONENT; defaults come from PayrollEventPoster.Components.</summary>
public class PayrollMappingService : TenantService
{
    public const string Prefix = "payroll.map.";

    /// <summary>Payroll components plus the money-event components (LH-140), so one screen and one set of settings cover both.</summary>
    public static Dictionary<string, (string Account, bool Debit)> AllComponents() =>
        PayrollEventPoster.Components.Concat(EmployeeMoneyEventPoster.ExtraComponents).ToDictionary(x => x.Key, x => x.Value);
    public PayrollMappingService(TenantDbFactory f, Guid t, Guid? u = null) : base(f, t, u) { }

    /// <summary>Seeds the default mapping for components that have none. Safe to call repeatedly.</summary>
    public async Task EnsureDefaultsAsync()
    {
        await using var db = Db();
        var have = (await db.TenantSettings.Where(x => x.Key.StartsWith(Prefix)).Select(x => x.Key).ToListAsync()).ToHashSet();
        foreach (var (comp, def) in AllComponents().Where(c => !have.Contains(Prefix + c.Key)))
            db.TenantSettings.Add(new Domain.Finance.TenantSetting { TenantId = TenantId, Key = Prefix + comp, Value = def.Account });
        await db.SaveChangesAsync();
    }

    public async Task<Dictionary<string, string>> GetAsync()
    {
        await using var db = Db();
        var set = await db.TenantSettings.AsNoTracking().Where(x => x.Key.StartsWith(Prefix)).ToDictionaryAsync(x => x.Key.Substring(Prefix.Length), x => x.Value);
        return AllComponents().ToDictionary(c => c.Key, c => set.TryGetValue(c.Key, out var v) ? v : c.Value.Account);
    }

    public async Task SetAsync(string component, string accountCode)
    {
        if (!AllComponents().ContainsKey(component)) throw new DomainRuleException($"Payroll component '{component}' is not mapped.");
        await using var db = Db();
        var acc = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Code == accountCode);
        if (acc == null || !acc.IsPosting || !acc.IsActive) throw new DomainRuleException($"Account '{accountCode}' is not an active posting account.");
        var key = Prefix + component;
        var row = await db.TenantSettings.FirstOrDefaultAsync(x => x.Key == key);
        var before = row?.Value ?? PayrollEventPoster.Components[component].Account;
        if (row == null) db.TenantSettings.Add(new Domain.Finance.TenantSetting { TenantId = TenantId, Key = key, Value = accountCode }); else row.Value = accountCode;
        db.AuditEntries.Add(new AuditEntry { TenantId = TenantId, UserId = UserId, Action = "payroll.map.update", Entity = "PayrollMapping", EntityId = component,
            Before = JsonSerializer.Serialize(new { account = before }), After = JsonSerializer.Serialize(new { account = accountCode }) });
        await db.SaveChangesAsync();
    }
}

/// <summary>LH-139: an ack is the stored posting for a payroll run - event id, journal, both totals, time. Green when PeopleHub's declared total and the posted journal total agree.</summary>
public record PayrollAckDto(string RunId, int CalcVersion, string Period, string EventId, Guid JournalId, decimal NetPayable,
    decimal PeopleHubTotal, decimal PostedTotal, string Status, bool Superseded, DateTime AckedUtc);

public class PayrollReconciliationService : TenantService
{
    public const decimal Tolerance = 0.005m;
    public PayrollReconciliationService(TenantDbFactory f, Guid t, Guid? u = null) : base(f, t, u) { }

    /// <summary>LH-140: the approved advances, loans and expense claims PeopleHub has posted here.</summary>
    public async Task<List<MoneyEventRow>> MoneyEventsAsync(int limit = 50)
    {
        await using var db = Db();
        var journals = await db.Journals.AsNoTracking()
            .Where(j => j.SourceType != null && j.SourceType.StartsWith("peoplehub_") && j.SourceType != "peoplehub_payroll")
            .OrderByDescending(j => j.PostedUtc).Take(limit).ToListAsync();
        var ids = journals.Select(j => j.Id).ToList();
        var sums = await db.JournalLines.AsNoTracking().Where(l => ids.Contains(l.JournalId))
            .GroupBy(l => l.JournalId).Select(g => new { g.Key, Amount = g.Sum(x => x.Debit) }).ToDictionaryAsync(x => x.Key, x => x.Amount);
        return journals.Select(j => new MoneyEventRow(j.SourceType!, j.Description, sums.TryGetValue(j.Id, out var a) ? a : 0m, j.Id, j.PostedUtc)).ToList();
    }

    public async Task<List<PayrollAckDto>> AcksAsync(DateTime? afterUtc = null, int limit = 500)
    {
        await using var db = Db();
        var q = db.PayrollPostings.AsNoTracking();
        if (afterUtc is { } a) q = q.Where(x => x.PostedUtc > a);
        var rows = await q.OrderBy(x => x.PostedUtc).ThenBy(x => x.RunId).Take(limit).ToListAsync();
        return rows.Select(r => new PayrollAckDto(r.RunId, r.CalcVersion, r.Period, r.EventId, r.JournalId, r.NetPayable, r.PeopleHubTotal, r.TotalDebit,
            string.IsNullOrEmpty(r.EventId) ? "unknown" : (Math.Abs(r.PeopleHubTotal - r.TotalDebit) <= Tolerance ? "green" : "red"),
            r.Superseded, r.PostedUtc)).ToList();
    }
}

/// <summary>LH-140: an approved advance, loan or expense claim from PeopleHub posts one journal, using the same account mapping as payroll.</summary>
public record MoneyEventRow(string SourceType, string Description, decimal Amount, Guid JournalId, DateTime PostedUtc);

public class EmployeeMoneyEventPoster : TenantService
{
    /// <summary>Money-event only components: where the money left the bank, and the expense side of a claim.</summary>
    public static readonly Dictionary<string, (string Account, bool Debit)> ExtraComponents = new()
    {
        ["settlement"] = ("1010", false), ["expense"] = ("5000", true), ["expensePayable"] = ("2100", false),
    };

    public EmployeeMoneyEventPoster(TenantDbFactory f, Guid t) : base(f, t) { }

    public async Task PostAsync(string type, System.Text.Json.JsonElement data)
    {
        var (debitComp, creditComp, idField, label, source) = type switch
        {
            "advance.approved" => ("advances", "settlement", "advanceId", "advance", "peoplehub_advance"),
            "loan.approved" => ("loans", "settlement", "loanId", "loan", "peoplehub_loan"),
            "expense.approved" => ("expense", "expensePayable", "claimId", "expense claim", "peoplehub_expense"),
            _ => throw new DomainRuleException($"Event type '{type}' does not post a money journal."),
        };
        var externalId = data.GetProperty(idField).GetString()!;
        var amount = Money.Round(data.GetProperty("amount").GetDecimal());
        if (amount <= 0) throw new DomainRuleException($"{label} '{externalId}' has a non-positive amount.");
        var date = data.TryGetProperty("approvedOn", out var d) && d.GetString() is { } s && DateOnly.TryParseExact(s, "yyyy-MM-dd", out var parsed)
            ? parsed : DateOnly.FromDateTime(DateTime.UtcNow);
        var description = $"PeopleHub {label} {externalId} approved";
        await using var db = Db();
        // A second delivery of the same approval (new event id, same business id) must not post twice.
        if (await db.Journals.AnyAsync(j => j.SourceType == source && j.Description == description)) return;
        var map = await db.TenantSettings.AsNoTracking().Where(x => x.Key.StartsWith(PayrollMappingService.Prefix))
            .ToDictionaryAsync(x => x.Key.Substring(PayrollMappingService.Prefix.Length), x => x.Value);
        var codes = (await db.Accounts.AsNoTracking().Select(a => a.Code).ToListAsync()).ToHashSet();
        string Acct(string comp) => map.TryGetValue(comp, out var m) ? m
            : PayrollEventPoster.Components.TryGetValue(comp, out var c) ? c.Account : ExtraComponents[comp].Account;
        var debit = Acct(debitComp); var credit = Acct(creditComp);
        if (!codes.Contains(debit)) throw new DomainRuleException($"Money event component '{debitComp}' is mapped to account '{debit}', which does not exist in this company's chart.");
        if (!codes.Contains(credit)) throw new DomainRuleException($"Money event component '{creditComp}' is mapped to account '{credit}', which does not exist in this company's chart.");
        Guid? cc = null;
        if (data.TryGetProperty("costCentreCode", out var c3) && c3.GetString() is { } ccCode)
            cc = (await db.CostCentres.AsNoTracking().FirstOrDefaultAsync(x => x.Code == ccCode))?.Id;
        await new LedgerService(F, TenantId).PostAsync(date, description,
            new[] { new PostingLine(debit, amount, 0, cc), new PostingLine(credit, 0, amount) }, source, null);
    }
}

/// <summary>LH-141: queues an outbound event for the worker to sign. A company with no active PeopleHub link queues nothing.</summary>
public static class Outbox
{
    public static async Task QueueAsync(TenantDbFactory f, Guid tenantId, string type, object data, Func<DateTime>? now = null)
    {
        await using var plat = f.Create(null, asAppRole: false);
        if (!await plat.IntegrationLinks.AsNoTracking().AnyAsync(l => l.LinkedTenantId == tenantId && l.Active)) return;
        await new JobQueue(f, tenantId, now).EnqueueAsync("outbox.publish", JsonSerializer.Serialize(new { type, data }), 3);
    }
}

/// <summary>LH-142: one page that answers "is the PeopleHub link healthy" - last event age, dead letters, events per type, and how long each payroll run took to ack.</summary>
public record IntegrationTypeCount(string Type, int Count);
public record IntegrationAckLag(string RunId, int CalcVersion, string Status, decimal? LagMinutes, DateTime AckedUtc);
public record IntegrationHealth(DateTime? LastEventUtc, int DeadLetters, int EventCount, List<IntegrationTypeCount> ByType, List<IntegrationAckLag> Acks);

public class IntegrationHealthService : TenantService
{
    public IntegrationHealthService(TenantDbFactory f, Guid t, Guid? u = null) : base(f, t, u) { }

    public async Task<IntegrationHealth> GetAsync()
    {
        await using var db = Db();
        var events = await db.WebhookEvents.AsNoTracking().Select(e => new { e.Type, e.EventId, e.ReceivedUtc }).ToListAsync();
        var byType = events.GroupBy(e => e.Type).Select(g => new IntegrationTypeCount(g.Key, g.Count())).OrderByDescending(x => x.Count).ToList();
        var dead = await db.Jobs.CountAsync(j => j.Status == JobStatus.DeadLetter);
        var received = events.Where(e => !string.IsNullOrEmpty(e.EventId)).GroupBy(e => e.EventId).ToDictionary(g => g.Key, g => g.Min(x => x.ReceivedUtc));
        var acks = await new PayrollReconciliationService(F, TenantId).AcksAsync(null, 50);
        var lag = acks.Select(a => new IntegrationAckLag(a.RunId, a.CalcVersion, a.Status,
            received.TryGetValue(a.EventId ?? "", out var sent) ? (decimal)Math.Round((a.AckedUtc - sent).TotalMinutes, 1) : null, a.AckedUtc)).ToList();
        return new IntegrationHealth(events.Count == 0 ? null : events.Max(e => e.ReceivedUtc), dead, events.Count, byType, lag);
    }
}
