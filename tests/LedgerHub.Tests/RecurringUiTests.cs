using System.Net;
using System.Text.RegularExpressions;
using LedgerHub.Domain.Identity;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-102: the recurring screen creates a template, posts what is due and shows the last month posted.
[Collection("env")]
public class RecurringUiTests : IAsyncLifetime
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
    public async Task T1_a_template_is_created_and_what_is_due_is_posted()
    {
        var c = await Login("admin", "Right-pass-1");
        var page = await c.GetStringAsync("/Recurring");
        Assert.Contains("Recurring journals", page);
        Assert.Contains("Create template", page);

        var create = await c.PostAsync("/Recurring/Create", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["code"] = "RJ1", ["description"] = "Rent", ["dayOfMonth"] = "1", ["startDate"] = "2026-01-01",
            ["debitAccount"] = "5100", ["creditAccount"] = "1000", ["amount"] = "500",
            ["__RequestVerificationToken"] = Token(page)
        }));
        Assert.Equal(HttpStatusCode.Redirect, create.StatusCode);
        page = await c.GetStringAsync("/Recurring");
        Assert.Contains("RJ1", page);
        Assert.Contains("5100 500.00", page);

        var run = await c.PostAsync("/Recurring/Generate", new FormUrlEncodedContent(new Dictionary<string, string>
            { ["__RequestVerificationToken"] = Token(page) }));
        Assert.Equal(HttpStatusCode.Redirect, run.StatusCode);
        page = await c.GetStringAsync("/Recurring");
        Assert.Contains("Posted 12 journals.", page);
        var year = DateTime.UtcNow.Year;
        Assert.Contains($"{year}-{DateTime.UtcNow.Month:00}", page);

        // A second run posts nothing more.
        await c.PostAsync("/Recurring/Generate", new FormUrlEncodedContent(new Dictionary<string, string>
            { ["__RequestVerificationToken"] = Token(page) }));
        Assert.Contains("Posted 0 journals.", await c.GetStringAsync("/Recurring"));
    }

    [Fact]
    public async Task T2_a_viewer_reads_the_list_but_cannot_post()
    {
        var v = await Login("viewer", "Viewer-pass-1");
        Assert.Equal(HttpStatusCode.OK, (await v.GetAsync("/Recurring")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await v.PostAsync("/Recurring/Create", new FormUrlEncodedContent(new Dictionary<string, string>
            { ["code"] = "X", ["description"] = "X", ["dayOfMonth"] = "1", ["startDate"] = "2026-01-01", ["debitAccount"] = "5100", ["creditAccount"] = "1000", ["amount"] = "1" }))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await v.PostAsync("/Recurring/Generate", new FormUrlEncodedContent(new Dictionary<string, string>()))).StatusCode);
    }
}
