using LedgerHub.Domain.Identity;
using LedgerHub.Infrastructure.Persistence;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

public class WebSecurityTests : IAsyncLifetime
{
    private SecurityFixture _f = null!;
    private WebApplicationFactory<Program> _app = null!;

    public async Task InitializeAsync()
    {
        _f = new SecurityFixture();
        await _f.Platform.CreateCompanyAsync("Acme", "acme", "a@x.com", "Right-pass-1");
        var t = (await _f.Factory.Create(null, asAppRole: false).Tenants.FirstAsync());
        await using (var db = _f.Factory.Create(t.Id))
        {
            var viewer = await db.Roles.FirstAsync(r => r.Name == "Viewer");
            db.Users.Add(new AppUser { TenantId = t.Id, UserName = "viewer", Email = "v@x.com", RoleId = viewer.Id, PasswordHash = PasswordHasher.Hash("Viewer-pass-1") });
            await db.SaveChangesAsync();
        }
        _app = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("ConnectionStrings:Default", _f.Db.ConnectionString);
            b.UseSetting("RateLimit:LoginPerMinute", "5");
        });
    }

    public async Task DisposeAsync() { _app.Dispose(); await _f.DisposeAsync(); }

    private static FormUrlEncodedContent Form(string user, string pass) => new(new Dictionary<string, string>
        { ["company"] = "acme", ["userName"] = user, ["password"] = pass });

    private async Task<HttpClient> LoggedIn(string user, string pass)
    {
        var c = _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var r = await c.PostAsync("/Account/Login", Form(user, pass));
        Assert.Equal(System.Net.HttpStatusCode.OK, r.StatusCode);
        return c;
    }

    [Fact]
    public async Task LH012_T1_role_without_permission_gets_403_admin_gets_200_anonymous_401()
    {
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, (await _app.CreateClient().GetAsync("/Admin/Ping")).StatusCode);
        var viewer = await LoggedIn("viewer", "Viewer-pass-1");
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, (await viewer.GetAsync("/Admin/Ping")).StatusCode);
        var admin = await LoggedIn("admin", "Right-pass-1");
        Assert.Equal(System.Net.HttpStatusCode.OK, (await admin.GetAsync("/Admin/Ping")).StatusCode);
        // T2: the denial was audited
        var t = await _f.Factory.Create(null, asAppRole: false).Tenants.FirstAsync();
        await using var db = _f.Factory.Create(t.Id);
        Assert.Contains(await db.AuditEntries.ToListAsync(), a => a.Action == "permission.denied" && a.EntityId == Permissions.UsersManage);
    }

    [Fact]
    public async Task LH011_T3_login_rate_limit_returns_429()
    {
        var c = _app.CreateClient();
        var codes = new List<int>();
        for (var i = 0; i < 8; i++) codes.Add((int)(await c.PostAsync("/Account/Login", Form("admin", "wrong"))).StatusCode);
        Assert.Contains(429, codes);
        Assert.DoesNotContain(429, codes.Take(5));
    }
}
