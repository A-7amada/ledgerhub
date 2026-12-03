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

public enum WebhookOutcome { Accepted, Duplicate, Unauthorized, BadSignature, BadPayload }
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
