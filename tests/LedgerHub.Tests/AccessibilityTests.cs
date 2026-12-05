using System.Net;
using System.Text.RegularExpressions;
using LedgerHub.Domain.Identity;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-095: the key pages declare their language and direction, label their controls, and head their tables.
[Collection("env")]
public class AccessibilityTests : IAsyncLifetime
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
        var r = await c.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string> { ["company"] = "acme", ["userName"] = "admin", ["password"] = "Right-pass-1" }));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return c;
    }

    private static void Check(string page, string html)
    {
        Assert.Contains("lang=", html);
        Assert.Contains("dir=", html);

        // every form control is labelled: a <label for=...>, a wrapping label, or an aria-label
        foreach (Match m in Regex.Matches(html, "<(input|select|textarea)\\b[^>]*>"))
        {
            var tag = m.Value;
            if (tag.Contains("type=\"hidden\"") || tag.Contains("type=\"submit\"") || tag.Contains("type=\"button\"")) continue;
            var id = Regex.Match(tag, "id=\"([^\"]+)\"").Groups[1].Value;
            var labelled = tag.Contains("aria-label=") ||
                           (id.Length > 0 && html.Contains($"for=\"{id}\"")) ||
                           Regex.IsMatch(html, $"<label[^>]*>\\s*(<[^>]+>\\s*)*<{tag}");
            Assert.True(labelled, $"{page}: control without a label: {tag}");
        }

        // every table has header cells
        foreach (Match m in Regex.Matches(html, "<table[^>]*>(.*?)</table>", RegexOptions.Singleline))
            if (m.Groups[1].Value.Contains("<tr"))
                Assert.Contains("<th", m.Groups[1].Value);
    }

    [Fact]
    public async Task T1_key_pages_pass_the_checklist()
    {
        var anon = _app.CreateClient();
        Check("/Account/Login", await anon.GetStringAsync("/Account/Login"));

        var c = await Login();
        foreach (var path in new[] { "/Sales", "/Finance/TrialBalance", "/Import", "/Console/Billing", "/Jobs" })
            Check(path, await c.GetStringAsync(path));

        // Arabic keeps the same structure and turns the page round
        var home = await c.GetStringAsync("/");
        var token = Regex.Match(home, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        var req = new HttpRequestMessage(HttpMethod.Post, "/Home/SetLanguage")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["culture"] = "ar", ["returnUrl"] = "/Sales", ["__RequestVerificationToken"] = token })
        };
        var resp = await c.SendAsync(req);
        Assert.Equal(HttpStatusCode.Redirect, resp.StatusCode);
        var arabic = System.Net.WebUtility.HtmlDecode(await c.GetStringAsync("/Sales"));
        Assert.Contains("dir=\"rtl\"", arabic);
        Assert.Contains("المبيعات", arabic);
    }
}
