using LedgerHub.Domain.Master;
using LedgerHub.Domain.Notify;
using LedgerHub.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-071 notifications centre. T1 preference respected, T2 templates in both languages,
// T3 an approval submission notifies the first step, T4 a WhatsApp preference needs a number.
public class NotificationsTests
{
    [Fact]
    public async Task T1_the_preference_decides_which_channels_are_used()
    {
        var f = new S2Fixture(); await using var _ = f;
        var (t, _, role) = await f.Company();
        var u = await f.User(t, "worker1", role);
        var svc = new NotificationService(f.Factory, t);

        await svc.SavePrefAsync(u, email: false, whatsapp: true, number: "+201000000001", language: "en");
        await svc.NotifyAsync(u, "leave.submitted", "/Portal", 2m, new DateOnly(2026, 12, 10));
        var d = await svc.MyDeliveriesAsync(u);
        Assert.Equal(3, d.Count);
        Assert.Equal("Sent", d.Single(x => x.Channel == "inapp").Status);
        Assert.Equal("Skipped", d.Single(x => x.Channel == "email").Status);
        Assert.Equal("Pending", d.Single(x => x.Channel == "whatsapp").Status);

        await svc.SavePrefAsync(u, email: true, whatsapp: false, number: null, language: "en");
        await svc.NotifyAsync(u, "approval.submitted", "/Approvals", "purchase request", 1250m);
        var email = await svc.MyDeliveriesAsync(u, 100);
        Assert.Equal("Pending", email.First(x => x.Channel == "email").Status);
        Assert.Equal("Skipped", email.First(x => x.Channel == "whatsapp").Status);
    }

    [Fact]
    public async Task T2_every_message_is_stored_in_both_languages()
    {
        var f = new S2Fixture(); await using var _ = f;
        var (t, _, role) = await f.Company();
        var u = await f.User(t, "worker1", role);
        var svc = new NotificationService(f.Factory, t);
        await svc.SavePrefAsync(u, email: true, whatsapp: false, number: null, language: "ar");

        var n = await svc.NotifyAsync(u, "approval.submitted", "/Approvals", "purchase request", 1250m);
        Assert.Contains("1,250.00", n.BodyEn);
        Assert.Contains("1,250.00", n.BodyAr);
        Assert.Contains("Approval", n.TitleEn);
        Assert.Contains("موافقة", n.TitleAr);
        Assert.Equal("ar", (await svc.PrefAsync(u)).Language);
    }

    [Fact]
    public async Task T3_submitting_an_approval_notifies_the_people_on_the_first_step()
    {
        var f = new S2Fixture(); await using var _ = f;
        var (t, admin, role) = await f.Company();
        var approver = await f.User(t, "approver1", role);
        var approvals = new ApprovalService(f.Factory, t);
        await approvals.AddChainAsync("purchase", 0, null, (1, role, null));
        await approvals.SubmitAsync("purchase", Guid.NewGuid(), 500m, admin);

        var svc = new NotificationService(f.Factory, t);
        var mine = Assert.Single(await svc.MineAsync(approver));
        Assert.Equal("approval.submitted", mine.TemplateCode);
        Assert.Equal("/Approvals", mine.LinkUrl);
        Assert.Equal(1, await svc.UnreadCountAsync(approver));
        Assert.Null(mine.ReadUtc);

        await svc.MarkReadAsync(approver, mine.Id);
        Assert.Equal(0, await svc.UnreadCountAsync(approver));
        await Assert.ThrowsAsync<DomainRuleException>(() => svc.MarkReadAsync(admin, mine.Id));
    }

    [Fact]
    public async Task T4_whatsapp_cannot_be_turned_on_without_a_number()
    {
        var f = new S2Fixture(); await using var _ = f;
        var (t, _, role) = await f.Company();
        var u = await f.User(t, "worker1", role);
        var svc = new NotificationService(f.Factory, t);
        await Assert.ThrowsAsync<DomainRuleException>(() => svc.SavePrefAsync(u, true, true, null, "en"));
        await Assert.ThrowsAsync<DomainRuleException>(() => svc.NotifyAsync(u, "no.such.template"));
    }
}
