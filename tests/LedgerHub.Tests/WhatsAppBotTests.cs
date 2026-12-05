using LedgerHub.Domain.Channels;
using LedgerHub.Domain.Workflow;
using LedgerHub.Domain.Master;
using LedgerHub.Domain.Workforce;
using LedgerHub.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-072 WhatsApp bot. T1 an unverified number is refused and a wrong code does not link,
// T2 approve needs a YES before it commits, T3 every bot action is audited.
public class WhatsAppBotTests
{
    private const string Number = "+20 100 000 0001";

    private static async Task<(S2Fixture f, Guid t, Guid admin, Guid role, Guid approver, WhatsAppBotService bot)> Setup()
    {
        var f = new S2Fixture(); var (t, admin, role) = await f.Company();
        var approver = await f.User(t, "approver1", role);
        var bot = new WhatsAppBotService(f.Factory, t);
        return (f, t, admin, role, approver, bot);
    }

    [Fact]
    public async Task T1_an_unverified_number_is_refused_and_a_wrong_code_does_not_link()
    {
        var (f, t, admin, role, approver, bot) = await Setup(); await using var _ = f;
        var reply = await bot.HandleAsync(Number, "payslip");
        Assert.Contains("not linked", reply);
        Assert.Null(await bot.ResolveAsync(Number));

        await bot.StartLinkAsync(approver, Number);
        await Assert.ThrowsAsync<DomainRuleException>(() => bot.VerifyAsync(approver, Number, "000000"));
        Assert.Null(await bot.ResolveAsync(Number));

        var code = await bot.StartLinkAsync(approver, Number);
        await bot.VerifyAsync(approver, Number, code);
        Assert.Equal(approver, await bot.ResolveAsync(Number));
        await Assert.ThrowsAsync<DomainRuleException>(() => bot.StartLinkAsync(admin, Number));
    }

    [Fact]
    public async Task T2_approve_waits_for_a_yes_before_it_commits()
    {
        var (f, t, admin, role, approver, bot) = await Setup(); await using var _ = f;
        var code = await bot.StartLinkAsync(approver, Number);
        await bot.VerifyAsync(approver, Number, code);

        var approvals = new ApprovalService(f.Factory, t);
        await approvals.AddChainAsync("purchase", 0, null, (1, role, null));
        var req = await approvals.SubmitAsync("purchase", Guid.NewGuid(), 900m, admin);

        var list = await bot.HandleAsync(Number, "approve");
        Assert.Contains("Waiting for you", list);
        var reference = req!.Id.ToString("N")[..6];
        Assert.Contains(reference, list);

        var asked = await bot.HandleAsync(Number, $"approve {reference}");
        Assert.Contains("Reply YES", asked);
        await using (var db = f.Factory.Create(t))
            Assert.Equal(ApprovalStatus.Pending, (await db.ApprovalRequests.FirstAsync(x => x.Id == req.Id)).Status);

        var done = await bot.HandleAsync(Number, "yes");
        Assert.Equal("Approved.", done);
        await using (var db = f.Factory.Create(t))
            Assert.Equal(ApprovalStatus.Approved, (await db.ApprovalRequests.FirstAsync(x => x.Id == req.Id)).Status);
    }

    [Fact]
    public async Task T3_every_bot_action_writes_an_audit_row_and_the_conversation_is_kept()
    {
        var (f, t, admin, role, approver, bot) = await Setup(); await using var _ = f;
        var code = await bot.StartLinkAsync(approver, Number);
        await bot.VerifyAsync(approver, Number, code);

        var approvals = new ApprovalService(f.Factory, t);
        await approvals.AddChainAsync("purchase", 0, null, (1, role, null));
        var req = await approvals.SubmitAsync("purchase", Guid.NewGuid(), 400m, admin);
        await bot.HandleAsync(Number, $"reject {req!.Id.ToString("N")[..6]}");
        Assert.Equal("Rejected.", await bot.HandleAsync(Number, "yes"));

        await using (var db = f.Factory.Create(t))
        {
            var actions = await db.AuditEntries.Where(a => a.Action.StartsWith("whatsapp.")).Select(a => a.Action).ToListAsync();
            Assert.Contains("whatsapp.link.started", actions);
            Assert.Contains("whatsapp.link.verified", actions);
            Assert.Contains("whatsapp.reject.requested", actions);
            Assert.Contains("whatsapp.reject", actions);
            Assert.Equal(ApprovalStatus.Rejected, (await db.ApprovalRequests.FirstAsync(x => x.Id == req.Id)).Status);
        }

        var convo = await bot.ConversationAsync(Number, 20);
        Assert.True(convo.Count >= 4);
        Assert.Contains(convo, m => m.Direction == "in" && m.Body == "yes");
        Assert.Contains(convo, m => m.Direction == "out" && m.Body == "Rejected.");
    }
}
