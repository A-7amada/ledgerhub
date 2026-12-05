using System.Net;
using LedgerHub.Domain.Identity;
using LedgerHub.Domain.Notify;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-071 screen
public class NotificationsUiTests : IAsyncLifetime
{
    private S2Fixture _f = null!; private WebApplicationFactory<Program> _app = null!; private Guid _t; private Guid _u1; private Guid _u2;

    public async Task InitializeAsync()
    {
        _f = new S2Fixture(); (_t, _, _) = await _f.Company("acme");
        await using (var db = _f.Factory.Create(_t))
        {
            var adminRole = await db.Roles.FirstAsync(r => r.Name == "Admin");
            var u1 = new AppUser { TenantId = _t, UserName = "worker1", Email = "w1@x.com", RoleId = adminRole.Id, PasswordHash = PasswordHasher.Hash("Worker-pass-1") };
            var u2 = new AppUser { TenantId = _t, UserName = "worker2", Email = "w2@x.com", RoleId = adminRole.Id, PasswordHash = PasswordHasher.Hash("Worker-pass-2") };
            db.Users.AddRange(u1, u2);
            await db.SaveChangesAsync();
            _u1 = u1.Id; _u2 = u2.Id;
        }
        _app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:Default", _f.Db.ConnectionString));
    }
    public async Task DisposeAsync() { _app.Dispose(); await _f.DisposeAsync(); }

    private async Task<HttpClient> Login(string user, string pass)
    {
        var c = _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var r = await c.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string> { ["company"] = "acme", ["userName"] = user, ["password"] = pass }));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return c;
    }

    [Fact]
    public async Task A_user_reads_only_their_own_notifications_and_can_set_preferences()
    {
        var svc = new NotificationService(_f.Factory, _t);
        var mine = await svc.NotifyAsync(_u1, "approval.submitted", "/Approvals", "purchase request", 1250m);
        await svc.NotifyAsync(_u2, "leave.submitted", "/Portal", 2m, new DateOnly(2026, 12, 10));

        var w = await Login("worker1", "Worker-pass-1");
        var html = System.Net.WebUtility.HtmlDecode(await w.GetStringAsync("/Notifications"));
        Assert.Contains("Approval needed", html);
        Assert.Contains("1,250.00", html);
        Assert.DoesNotContain("Leave request sent", html);

        var read = await w.PostAsync("/Notifications/Read", new FormUrlEncodedContent(new Dictionary<string, string> { ["id"] = mine.Id.ToString() }));
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        await using (var db = _f.Factory.Create(_t))
            Assert.NotNull((await db.Notifications.FirstAsync(x => x.Id == mine.Id)).ReadUtc);

        var prefs = await w.PostAsync("/Notifications/Prefs", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["email"] = "false", ["whatsapp"] = "true", ["number"] = "+201000000001", ["lang"] = "ar",
        }));
        Assert.Equal(HttpStatusCode.OK, prefs.StatusCode);
        await using (var db = _f.Factory.Create(_t))
        {
            var p = await db.NotificationPreferences.FirstAsync(x => x.UserId == _u1);
            Assert.False(p.EmailEnabled); Assert.True(p.WhatsAppEnabled); Assert.Equal("+201000000001", p.WhatsAppNumber); Assert.Equal("ar", p.Language);
        }

        var test = await w.PostAsync("/Notifications/Test", new FormUrlEncodedContent(new Dictionary<string, string>()));
        Assert.Equal(HttpStatusCode.OK, test.StatusCode);
        await using (var db = _f.Factory.Create(_t))
        {
            var t = await db.Notifications.Where(x => x.UserId == _u1 && x.TemplateCode == "test.message").ToListAsync();
            Assert.Single(t);
        }

        var anon = _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        Assert.NotEqual(HttpStatusCode.OK, (await anon.GetAsync("/Notifications")).StatusCode);
    }
}
