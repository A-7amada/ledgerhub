using System.Net;
using System.Text.RegularExpressions;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-098: the sales create form keeps the project it was given, and that revenue lands on the project margin.
[Collection("env")]
public class SalesProjectUiTests : IAsyncLifetime
{
    private S2Fixture _f = null!; private WebApplicationFactory<Program> _app = null!; private Guid _t;

    public async Task InitializeAsync()
    {
        _f = new S2Fixture();
        (_t, _, _) = await _f.Company("acme");
        await new SubscriptionService(_f.Factory).SetAsync(SubscriptionService.OperatorEmailsKey, "a@x.com");
        _app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:Default", _f.Db.ConnectionString));
    }

    public async Task DisposeAsync() { _app.Dispose(); await _f.DisposeAsync(); }

    private async Task<HttpClient> Login()
    {
        var c = _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        var r = await c.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
            { ["company"] = "acme", ["userName"] = "admin", ["password"] = "Right-pass-1" }));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return c;
    }

    private static string Token(string html) =>
        Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;

    [Fact]
    public async Task T1_invoice_created_with_a_project_keeps_it_and_lands_on_the_margin()
    {
        var cust = await new PartyService(_f.Factory, _t).AddAsync("Customer", "C1", "Cust", "123456789", 0, 30);
        var proj = await new ProjectService(_f.Factory, _t).AddAsync("PRJ-UI", "UI project");
        var c = await Login();
        var page = await c.GetStringAsync("/Sales");
        var form = new Dictionary<string, string>
        {
            ["customerId"] = cust.Party.Id.ToString(), ["date"] = "2026-12-10", ["desc"] = "work",
            ["qty"] = "1", ["price"] = "10000", ["taxRate"] = "0", ["projectId"] = proj.Id.ToString(),
            ["__RequestVerificationToken"] = Token(page)
        };
        var created = await c.PostAsync("/Sales/Create", new FormUrlEncodedContent(form));
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);

        await using (var db = _f.Factory.Create(_t))
        {
            var inv = await db.SalesInvoices.OrderByDescending(i => i.Number).FirstAsync();
            Assert.Equal(proj.Id, inv.ProjectId);
            Assert.Equal(10000m, inv.Net);
        }

        var list = await c.GetStringAsync("/Sales");
        var invoiceId = Regex.Match(list, "asp-action=\"Submit\"|name=\"id\" value=\"([0-9a-f-]+)\"").Groups[1].Value;
        await using (var db = _f.Factory.Create(_t))
        {
            var inv = await db.SalesInvoices.OrderByDescending(i => i.Number).FirstAsync();
            invoiceId = inv.Id.ToString();
        }
        var submitted = await c.PostAsync("/Sales/Submit", new FormUrlEncodedContent(new Dictionary<string, string>
            { ["id"] = invoiceId, ["__RequestVerificationToken"] = Token(list) }));
        Assert.Equal(HttpStatusCode.Redirect, submitted.StatusCode);

        var margin = await c.GetStringAsync("/Projects/Margin?year=2026");
        Assert.Contains("PRJ-UI", margin);
        Assert.Contains("10,000.00", margin);
    }
}
