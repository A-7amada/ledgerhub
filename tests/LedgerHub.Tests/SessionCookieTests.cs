using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace LedgerHub.Tests;

// LH-146: the proxy's forwarded scheme is trusted, so the session cookie is marked Secure on real traffic.
[Collection("env")]
public class SessionCookieTests : IAsyncLifetime
{
    private S2Fixture _f = null!; private WebApplicationFactory<Program> _app = null!;

    public async Task InitializeAsync()
    {
        _f = new S2Fixture();
        await _f.Company("acme");
        _app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:Default", _f.Db.ConnectionString));
    }

    public async Task DisposeAsync() { _app.Dispose(); await _f.DisposeAsync(); }

    private static FormUrlEncodedContent Login() => new(new Dictionary<string, string>
        { ["company"] = "acme", ["userName"] = "admin", ["password"] = "Right-pass-1" });

    [Fact]
    public async Task T1_a_request_forwarded_as_https_gets_a_secure_httponly_samesite_lax_cookie()
    {
        var c = _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        var req = new HttpRequestMessage(HttpMethod.Post, "/Account/Login") { Content = Login() };
        req.Headers.Add("X-Forwarded-Proto", "https");
        var r = await c.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var cookie = r.Headers.GetValues("Set-Cookie").Single(v => v.StartsWith(".AspNetCore.Cookies="));
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task T3_plain_http_without_the_header_does_not_flag_the_cookie_secure()
    {
        // Baseline: without the proxy header the app sees plain HTTP, so SameAsRequest leaves Secure off.
        var c = _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        var r = await c.PostAsync("/Account/Login", Login());
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var cookie = r.Headers.GetValues("Set-Cookie").Single(v => v.StartsWith(".AspNetCore.Cookies="));
        Assert.DoesNotContain("secure", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task T2_the_forwarded_scheme_is_trusted_so_https_pages_answer_without_a_redirect_loop()
    {
        var c = _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        var page = new HttpRequestMessage(HttpMethod.Get, "/Account/Login");
        page.Headers.Add("X-Forwarded-Proto", "https");
        var r = await c.SendAsync(page);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        // Signed in over the forwarded scheme, a protected page is served rather than bounced.
        var login = new HttpRequestMessage(HttpMethod.Post, "/Account/Login") { Content = Login() };
        login.Headers.Add("X-Forwarded-Proto", "https");
        Assert.Equal(HttpStatusCode.OK, (await c.SendAsync(login)).StatusCode);
        var home = new HttpRequestMessage(HttpMethod.Get, "/");
        home.Headers.Add("X-Forwarded-Proto", "https");
        Assert.Equal(HttpStatusCode.OK, (await c.SendAsync(home)).StatusCode);
    }
}
