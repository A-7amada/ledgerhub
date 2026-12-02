using System.Xml.Linq;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace LedgerHub.Tests;

// LH-002: Arabic RTL shell, resource-only strings.
public class LocalizationTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _f;
    public LocalizationTests(WebApplicationFactory<Program> f) => _f = f;

    private static string RepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "LedgerHub.sln"))) d = d.Parent;
        return d!.FullName;
    }

    [Fact]
    public async Task Default_is_english_ltr()
    {
        var c = _f.CreateClient();
        var html = await c.GetStringAsync("/");
        Assert.Contains("dir=\"ltr\"", html);
    }

    [Fact]
    public async Task Switch_to_arabic_sets_rtl_and_persists_in_cookie()
    {
        var c = _f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var home = await c.GetStringAsync("/");
        var token = Regex.Match(home, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        var req = new HttpRequestMessage(HttpMethod.Post, "/Home/SetLanguage")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
                { ["culture"] = "ar", ["returnUrl"] = "/", ["__RequestVerificationToken"] = token })
        };
        var resp = await c.SendAsync(req);
        Assert.Equal(System.Net.HttpStatusCode.Redirect, resp.StatusCode);
        var cookie = resp.Headers.GetValues("Set-Cookie").First().Split(';')[0];
        var get = new HttpRequestMessage(HttpMethod.Get, "/");
        get.Headers.Add("Cookie", cookie);
        var html = System.Net.WebUtility.HtmlDecode(await (await c.SendAsync(get)).Content.ReadAsStringAsync());
        Assert.Contains("dir=\"rtl\"", html);
        Assert.Contains("أهلا بك", html);
    }

    [Fact]
    public void Arabic_resource_has_every_english_key()
    {
        var dir = Path.Combine(RepoRoot(), "src", "LedgerHub.Web", "Resources");
        static HashSet<string> Keys(string p) =>
            XDocument.Load(p).Descendants("data").Select(x => (string)x.Attribute("name")!).ToHashSet();
        var en = Keys(Path.Combine(dir, "SharedResource.resx"));
        var ar = Keys(Path.Combine(dir, "SharedResource.ar.resx"));
        Assert.Empty(en.Except(ar));
    }

    [Fact]
    public void Layout_has_no_hardcoded_visible_text()
    {
        var html = File.ReadAllText(Path.Combine(RepoRoot(), "src", "LedgerHub.Web", "Views", "Shared", "_Layout.cshtml"));
        var body = html[html.IndexOf("<body>", StringComparison.Ordinal)..];
        // text between tags that is not a Razor expression and contains letters
        var hits = Regex.Matches(body, @">([^<>@]*[A-Za-z\u0600-\u06FF][^<>@]*)<")
            .Select(m => m.Groups[1].Value.Trim()).Where(s => s.Length > 0).ToList();
        Assert.Empty(hits);
    }
}
