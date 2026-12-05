using System.Net;
using System.Text.RegularExpressions;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using LedgerHub.Domain.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-100: the fixed asset screens create a category and an asset, run depreciation and show the register.
[Collection("env")]
public class AssetsUiTests : IAsyncLifetime
{
    private S2Fixture _f = null!; private WebApplicationFactory<Program> _app = null!;

    public async Task InitializeAsync()
    {
        _f = new S2Fixture();
        var (t, _, _) = await _f.Company("acme");
        await using (var db = _f.Factory.Create(t))
        {
            var viewer = await db.Roles.FirstAsync(r => r.Name == "Viewer");
            db.Users.Add(new AppUser { TenantId = t, UserName = "viewer", Email = "v@x.com", RoleId = viewer.Id, PasswordHash = PasswordHasher.Hash("Viewer-pass-1") });
            await db.SaveChangesAsync();
        }
        await new SubscriptionService(_f.Factory).SetAsync(SubscriptionService.OperatorEmailsKey, "a@x.com");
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
    public async Task T1_category_asset_depreciation_and_register_through_the_ui()
    {
        var c = await Login("admin", "Right-pass-1");
        var page = await c.GetStringAsync("/Assets");
        Assert.Contains("Fixed assets", page);
        Assert.Contains("Life in months", page);

        var cat = await c.PostAsync("/Assets/AddCategory", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["code"] = "MACH", ["name"] = "Machines", ["lifeMonths"] = "48", ["residualPercent"] = "0",
            ["__RequestVerificationToken"] = Token(page)
        }));
        Assert.Equal(HttpStatusCode.Redirect, cat.StatusCode);

        page = await c.GetStringAsync("/Assets");
        Assert.Contains("MACH", page);
        var catId = Regex.Match(page, "<option value=\"([0-9a-f-]{36})\">MACH").Groups[1].Value;
        Assert.NotEmpty(catId);

        var asset = await c.PostAsync("/Assets/AddAsset", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["code"] = "M1", ["name"] = "Machine", ["categoryId"] = catId, ["cost"] = "12000",
            ["purchaseDate"] = "2026-01-01", ["__RequestVerificationToken"] = Token(page)
        }));
        Assert.Equal(HttpStatusCode.Redirect, asset.StatusCode);

        page = await c.GetStringAsync("/Assets");
        Assert.Contains("M1", page);
        Assert.Contains("12000.00", page);

        var run = await c.PostAsync("/Assets/Depreciate", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["year"] = "2026", ["month"] = "1", ["__RequestVerificationToken"] = Token(page)
        }));
        Assert.Equal(HttpStatusCode.Redirect, run.StatusCode);

        page = await c.GetStringAsync("/Assets");
        Assert.Contains("250.00", page);
        Assert.Contains("2026-01", page);
        var register = await c.GetStringAsync("/Assets/Register");
        Assert.Contains("12000.00", register);
        Assert.Contains("250.00", register);
        Assert.Contains("11750.00", register);
    }

    [Fact]
    public async Task T2_viewer_reads_the_register_but_cannot_post()
    {
        var v = await Login("viewer", "Viewer-pass-1");
        Assert.Equal(HttpStatusCode.OK, (await v.GetAsync("/Assets")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await v.GetAsync("/Assets/Register")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await v.PostAsync("/Assets/AddAsset", new FormUrlEncodedContent(new Dictionary<string, string>
            { ["code"] = "M9", ["name"] = "Nope", ["cost"] = "1", ["purchaseDate"] = "2026-01-01" }))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await v.PostAsync("/Assets/Depreciate", new FormUrlEncodedContent(new Dictionary<string, string>
            { ["year"] = "2026", ["month"] = "1" }))).StatusCode);
    }
}
