using System.Security.Cryptography;
using System.Text;
using LedgerHub.Domain.Audit;
using LedgerHub.Domain.Channels;
using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Services;

/// <summary>
/// LH-072 WhatsApp bot: payslip, leave balances, and approve or reject with a confirmation step.
/// A number only counts once the user has verified it with a one-time code, and an approval never
/// commits on the first message: the bot asks and waits for YES. No WhatsApp provider is configured
/// on the free tier yet, so replies are stored and shown in the app instead of being delivered.
/// </summary>
public class WhatsAppBotService : TenantService
{
    private readonly Func<DateTime> _now;
    public WhatsAppBotService(TenantDbFactory f, Guid t, Guid? u = null, Func<DateTime>? now = null) : base(f, t, u)
        => _now = now ?? (() => DateTime.UtcNow);

    public static string Normalize(string number) => new(number.Where(char.IsDigit).ToArray());

    private static string Hash(string number, string code) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{number}:{code}"))).ToLowerInvariant();

    /// <summary>Starts a link and returns the one-time code. With no provider connected the caller shows it in the app.</summary>
    public async Task<string> StartLinkAsync(Guid userId, string number)
    {
        var n = Normalize(number);
        if (n.Length < 8) throw new DomainRuleException("A WhatsApp number needs its country code.");
        await using var db = Db();
        var taken = await db.WhatsAppLinks.AsNoTracking().FirstOrDefaultAsync(x => x.Number == n && x.UserId != userId && x.VerifiedUtc != null);
        if (taken != null) throw new DomainRuleException("That WhatsApp number is already linked to another user.");
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        var link = await db.WhatsAppLinks.FirstOrDefaultAsync(x => x.UserId == userId && x.Number == n);
        if (link == null) { link = new WhatsAppLink { TenantId = TenantId, UserId = userId, Number = n, CreatedUtc = _now() }; db.WhatsAppLinks.Add(link); }
        link.CodeHash = Hash(n, code);
        link.CodeExpiresUtc = _now().AddMinutes(15);
        link.VerifiedUtc = null;
        db.AuditEntries.Add(new AuditEntry { TenantId = TenantId, UserId = userId, Action = "whatsapp.link.started", Entity = "WhatsAppLink", EntityId = link.Id.ToString() });
        await db.SaveChangesAsync();
        return code;
    }

    public async Task VerifyAsync(Guid userId, string number, string code)
    {
        var n = Normalize(number);
        await using var db = Db();
        var link = await db.WhatsAppLinks.FirstOrDefaultAsync(x => x.UserId == userId && x.Number == n)
                   ?? throw new DomainRuleException("Start the link first.");
        if (link.CodeExpiresUtc == null || link.CodeExpiresUtc < _now()) throw new DomainRuleException("That code has expired. Start again.");
        if (link.CodeHash != Hash(n, code.Trim())) throw new DomainRuleException("That code is not right.");
        link.VerifiedUtc = _now();
        link.CodeHash = null;
        link.CodeExpiresUtc = null;
        db.AuditEntries.Add(new AuditEntry { TenantId = TenantId, UserId = userId, Action = "whatsapp.link.verified", Entity = "WhatsAppLink", EntityId = link.Id.ToString() });
        await db.SaveChangesAsync();
    }

    public async Task<IReadOnlyList<WhatsAppLink>> MyLinksAsync(Guid userId)
    {
        await using var db = Db();
        return await db.WhatsAppLinks.AsNoTracking().Where(x => x.UserId == userId).OrderByDescending(x => x.CreatedUtc).ToListAsync();
    }

    public async Task<Guid?> ResolveAsync(string number)
    {
        var n = Normalize(number);
        await using var db = Db();
        var link = await db.WhatsAppLinks.AsNoTracking().FirstOrDefaultAsync(x => x.Number == n && x.VerifiedUtc != null);
        return link?.UserId;
    }

    public async Task<IReadOnlyList<WhatsAppMessage>> ConversationAsync(string number, int take = 50)
    {
        var n = Normalize(number);
        await using var db = Db();
        return await db.WhatsAppMessages.AsNoTracking().Where(x => x.Number == n).OrderByDescending(x => x.AtUtc).Take(take).ToListAsync();
    }

    /// <summary>Handles one inbound message and returns the reply text. Every message is stored either way.</summary>
    public async Task<string> HandleAsync(string number, string text)
    {
        var n = Normalize(number);
        var body = (text ?? "").Trim();
        var userId = await ResolveAsync(n);
        string reply;
        if (userId == null)
        {
            reply = "This number is not linked to a LedgerHub user yet. Open LedgerHub, link your WhatsApp number and reply with the code.";
            await LogAsync(n, null, body, reply);
            return reply;
        }
        reply = await DispatchAsync(userId.Value, n, body);
        await LogAsync(n, userId, body, reply);
        return reply;
    }

    private async Task<string> DispatchAsync(Guid userId, string number, string body)
    {
        var cmd = body.ToLowerInvariant();
        if (cmd == "payslip" || cmd == "salary") return await PayslipAsync(userId);
        if (cmd == "leave") return await LeaveAsync(userId);
        if (cmd == "approve" || cmd == "approvals" || cmd == "pending") return await ListPendingAsync(userId);
        if (cmd == "no" || cmd == "cancel")
        {
            await using var db = Db();
            var open = await db.WhatsAppPendingActions.Where(x => x.UserId == userId && x.DoneUtc == null).ToListAsync();
            foreach (var a in open) a.DoneUtc = _now();
            await db.SaveChangesAsync();
            return open.Count == 0 ? "Nothing was waiting to be confirmed." : "Cancelled.";
        }
        if (cmd == "yes") return await ConfirmAsync(userId);
        if (cmd.StartsWith("approve ")) return await PrepareAsync(userId, "approve", cmd[8..].Trim());
        if (cmd.StartsWith("reject ")) return await PrepareAsync(userId, "reject", cmd[7..].Trim());
        return "Commands: payslip, leave, approve (list what is waiting), approve <ref>, reject <ref>, yes, no.";
    }

    private async Task<string> PayslipAsync(Guid userId)
    {
        var portal = new PortalService(F, TenantId, userId);
        try
        {
            var rows = await portal.MyPayslipsAsync(userId);
            if (rows.Count == 0) return "You have no payslip yet.";
            var p = rows[0];
            return $"Payslip {p.Year}-{p.Month:00}: gross {p.Gross:N2}, deductions {(p.Insurance + p.Tax + p.LoanDeduction):N2}, net {p.Net:N2} ({p.RunStatus}).";
        }
        catch (DomainRuleException ex) { return ex.Message; }
    }

    private async Task<string> LeaveAsync(Guid userId)
    {
        await using var db = Db();
        var portal = new PortalService(F, TenantId, userId);
        try { await portal.MeAsync(userId); }
        catch (DomainRuleException ex) { return ex.Message; }
        var types = await db.LeaveTypes.AsNoTracking().OrderBy(t => t.Code).ToListAsync();
        if (types.Count == 0) return "No leave types are set up yet.";
        var parts = new List<string>();
        foreach (var t in types) parts.Add($"{t.Code}: {await portal.MyBalanceAsync(userId, t.Id):N1} day(s) left");
        return "Leave - " + string.Join("; ", parts);
    }

    private async Task<string> ListPendingAsync(Guid userId)
    {
        var inbox = await new ApprovalService(F, TenantId, userId).InboxAsync(userId);
        if (inbox.Count == 0) return "Nothing is waiting for your approval.";
        var lines = inbox.Take(10).Select(r => $"{Ref(r.Id)} {r.DocType} {r.Amount:N2}");
        return "Waiting for you:\n" + string.Join("\n", lines) + "\nReply 'approve <ref>' or 'reject <ref>'.";
    }

    private static string Ref(Guid id) => id.ToString("N")[..6];

    private async Task<string> PrepareAsync(Guid userId, string kind, string reference)
    {
        var inbox = await new ApprovalService(F, TenantId, userId).InboxAsync(userId);
        var match = inbox.FirstOrDefault(r => Ref(r.Id).StartsWith(reference, StringComparison.OrdinalIgnoreCase));
        if (match == null) return "No request in your inbox matches that reference.";
        await using var db = Db();
        var open = await db.WhatsAppPendingActions.Where(x => x.UserId == userId && x.DoneUtc == null).ToListAsync();
        foreach (var a in open) a.DoneUtc = _now();
        db.WhatsAppPendingActions.Add(new WhatsAppPendingAction { TenantId = TenantId, UserId = userId, Kind = kind, RequestId = match.Id, ExpiresUtc = _now().AddMinutes(10) });
        db.AuditEntries.Add(new AuditEntry { TenantId = TenantId, UserId = userId, Action = $"whatsapp.{kind}.requested", Entity = "ApprovalRequest", EntityId = match.Id.ToString() });
        await db.SaveChangesAsync();
        return $"Reply YES to {kind} {match.DocType} for {match.Amount:N2} ({Ref(match.Id)}). This expires in 10 minutes.";
    }

    private async Task<string> ConfirmAsync(Guid userId)
    {
        await using var db = Db();
        var action = await db.WhatsAppPendingActions.Where(x => x.UserId == userId && x.DoneUtc == null).OrderByDescending(x => x.ExpiresUtc).FirstOrDefaultAsync();
        if (action == null) return "Nothing is waiting to be confirmed.";
        if (action.ExpiresUtc < _now())
        {
            action.DoneUtc = _now();
            await db.SaveChangesAsync();
            return "That confirmation expired. Send the approve command again.";
        }
        action.DoneUtc = _now();
        await db.SaveChangesAsync();
        var approvals = new ApprovalService(F, TenantId, userId);
        try
        {
            if (action.Kind == "approve") await approvals.ApproveAsync(action.RequestId, userId);
            else await approvals.RejectAsync(action.RequestId, userId, "Rejected from WhatsApp");
        }
        catch (DomainRuleException ex) { return ex.Message; }
        await using var db2 = Db();
        db2.AuditEntries.Add(new AuditEntry { TenantId = TenantId, UserId = userId, Action = $"whatsapp.{action.Kind}", Entity = "ApprovalRequest", EntityId = action.RequestId.ToString() });
        await db2.SaveChangesAsync();
        return action.Kind == "approve" ? "Approved." : "Rejected.";
    }

    private async Task LogAsync(string number, Guid? userId, string body, string reply)
    {
        await using var db = Db();
        var now = _now();
        db.WhatsAppMessages.Add(new WhatsAppMessage { TenantId = TenantId, UserId = userId, Number = number, Direction = "in", Body = body, AtUtc = now });
        db.WhatsAppMessages.Add(new WhatsAppMessage { TenantId = TenantId, UserId = userId, Number = number, Direction = "out", Body = reply, AtUtc = now.AddMilliseconds(1) });
        await db.SaveChangesAsync();
    }
}
