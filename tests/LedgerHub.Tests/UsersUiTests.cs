using System.Net;
using System.Text.RegularExpressions;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-145: the users screen adds a user, deactivates them and resets a password through the real controllers.
[Collection("env")]
public class UsersUiTests : IAsyncLifetime
{
    private S2Fixture _f = null!; private WebApplicationFactory<Program> _app = null!; private Guid _t;

    public async Task InitializeAsync()
    {
        _f = new S2Fixture();
        var (t, _, _) = await _f.Company("acme");
        _t = t;
        await using (var db = _f.Factory.Create(t))
        {
            var viewer = await db.Roles.FirstAsync(r => r.Name == "Viewer");
            db.Users.Add(new LedgerHub.Domain.Identity.AppUser { TenantId = t, UserName = "viewer", Email = "v@x.com", RoleId = viewer.Id, PasswordHash = PasswordHasher.Hash("Viewer-pass-1") });
            await db.SaveChangesAsync();
        }
        _app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:Default", _f.Db.ConnectionString));
    }

    public async Task DisposeAsync() { _app.Dispose(); await _f.DisposeAsync(); }

    private async Task<HttpClient> Login(string user, string password)
    {
        var c = _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        var r = await c.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
            { ["company"] = "acme", ["userName"] = user, ["password"] = password }));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return c;
    }

    private static string Token(string html) =>
        Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;

    [Fact]
    public async Task T1_a_user_is_added_deactivated_and_reset_through_the_screen()
    {
        var c = await Login("admin", "Right-pass-1");
        var page = await c.GetStringAsync("/Users");
        Assert.Contains("Users and roles", page);
        Assert.Contains("Add user", page);

        var viewerRole = Regex.Match(page, "<option value=\"([0-9a-f-]+)\">Viewer</option>").Groups[1].Value;
        Assert.False(string.IsNullOrEmpty(viewerRole), "the form should offer the Viewer role");

        var add = await c.PostAsync("/Users/Add", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["userName"] = "sam", ["email"] = "sam@x.com", ["roleId"] = viewerRole, ["password"] = "Sam-pass-1",
            ["__RequestVerificationToken"] = Token(page)
        }));
        Assert.Equal(HttpStatusCode.Redirect, add.StatusCode);
        page = await c.GetStringAsync("/Users");
        Assert.Contains("sam", page);

        await Login("sam", "Sam-pass-1");

        Guid samId;
        await using (var db = _f.Factory.Create(_t))
            samId = (await db.Users.FirstAsync(u => u.UserName == "sam")).Id;
        page = await c.GetStringAsync("/Users");
        var off = await c.PostAsync("/Users/Deactivate", new FormUrlEncodedContent(new Dictionary<string, string>
            { ["id"] = samId.ToString(), ["__RequestVerificationToken"] = Token(page) }));
        Assert.Equal(HttpStatusCode.Redirect, off.StatusCode);
        page = await c.GetStringAsync("/Users");
        Assert.Contains("Inactive", page);

        var dead = _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        var refused = await dead.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
            { ["company"] = "acme", ["userName"] = "sam", ["password"] = "Sam-pass-1" }));
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);

        var reset = await c.PostAsync("/Users/Reset", new FormUrlEncodedContent(new Dictionary<string, string>
            { ["id"] = samId.ToString(), ["password"] = "Fresh-pass-1", ["__RequestVerificationToken"] = Token(page) }));
        Assert.Equal(HttpStatusCode.Redirect, reset.StatusCode);
    }

    [Fact]
    public async Task T2_a_user_without_the_permission_is_refused()
    {
        var v = await Login("viewer", "Viewer-pass-1");
        Assert.Equal(HttpStatusCode.Forbidden, (await v.GetAsync("/Users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await v.PostAsync("/Users/Add", new FormUrlEncodedContent(new Dictionary<string, string>
            { ["userName"] = "x1", ["email"] = "x@x.com", ["roleId"] = Guid.NewGuid().ToString(), ["password"] = "Xxx-pass-1" }))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await v.PostAsync("/Users/Deactivate", new FormUrlEncodedContent(new Dictionary<string, string> { ["id"] = Guid.NewGuid().ToString() }))).StatusCode);
    }
}
