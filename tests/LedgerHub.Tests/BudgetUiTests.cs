using System.Net;
using System.Text.RegularExpressions;
using LedgerHub.Domain.Identity;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-101: the budget screen sets a monthly amount, shows it against the ledger and keeps the threshold settings.
[Collection("env")]
public class BudgetUiTests : IAsyncLifetime
{
    private S2Fixture _f = null!; private WebApplicationFactory<Program> _app = null!; private Guid _cc;

    public async Task InitializeAsync()
    {
        _f = new S2Fixture();
        var (t, _, _) = await _f.Company("acme");
        _cc = (await new OrganizationService(_f.Factory, t).AddCostCentreAsync("CC1", "مركز", "Centre one")).Id;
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
    public async Task T1_a_monthly_budget_is_set_and_shown_against_the_ledger()
    {
        var c = await Login("admin", "Right-pass-1");
        var page = await c.GetStringAsync("/Budgets?year=2026");
        Assert.Contains("Set a monthly budget", page);
        Assert.Contains("Warn at percent", page);

        var cc = await c.PostAsync("/Budgets/AddCostCentre", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["code"] = "CC2", ["nameEn"] = "Centre two", ["nameAr"] = "مركز اثنين", ["year"] = "2026",
            ["__RequestVerificationToken"] = Token(page)
        }));
        Assert.Equal(HttpStatusCode.Redirect, cc.StatusCode);
        page = await c.GetStringAsync("/Budgets?year=2026");
        Assert.Contains("CC2", page);

        var set = await c.PostAsync("/Budgets/Set", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["costCentreId"] = _cc.ToString(), ["year"] = "2026", ["month"] = "1", ["amount"] = "1000",
            ["__RequestVerificationToken"] = Token(page)
        }));
        Assert.Equal(HttpStatusCode.Redirect, set.StatusCode);

        page = await c.GetStringAsync("/Budgets?year=2026");
        Assert.Contains("CC1", page);
        Assert.Contains("1000.00", page);

        var settings = await c.PostAsync("/Budgets/Threshold", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["year"] = "2026", ["warnPercent"] = "90", ["blocking"] = "true", ["__RequestVerificationToken"] = Token(page)
        }));
        Assert.Equal(HttpStatusCode.Redirect, settings.StatusCode);
        page = await c.GetStringAsync("/Budgets?year=2026");
        Assert.Contains("90%", page);
        Assert.Contains("on", page);
    }

    [Fact]
    public async Task T2_a_viewer_reads_the_report_but_cannot_set_a_budget()
    {
        var v = await Login("viewer", "Viewer-pass-1");
        Assert.Equal(HttpStatusCode.OK, (await v.GetAsync("/Budgets?year=2026")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await v.PostAsync("/Budgets/Set", new FormUrlEncodedContent(new Dictionary<string, string>
            { ["costCentreId"] = _cc.ToString(), ["year"] = "2026", ["month"] = "1", ["amount"] = "1" }))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await v.PostAsync("/Budgets/Threshold", new FormUrlEncodedContent(new Dictionary<string, string>
            { ["year"] = "2026", ["warnPercent"] = "50" }))).StatusCode);
    }
}
