using System.Net;
using Npgsql;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace LedgerHub.Tests;

// LH-147: the data protection key ring is stored in the database, so a restart does not sign everybody out.
[Collection("env")]
public class DataProtectionKeyTests : IAsyncLifetime
{
    private S2Fixture _f = null!;

    public async Task InitializeAsync()
    {
        _f = new S2Fixture();
        await _f.Company("acme");
    }

    public async Task DisposeAsync() => await _f.DisposeAsync();

    private WebApplicationFactory<Program> Host() =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:Default", _f.Db.ConnectionString));

    private static async Task<string> SignIn(HttpClient c)
    {
        var r = await c.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
            { ["company"] = "acme", ["userName"] = "admin", ["password"] = "Right-pass-1" }));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var cookie = r.Headers.GetValues("Set-Cookie").Single(v => v.StartsWith(".AspNetCore.Cookies="));
        return cookie.Split(';')[0];
    }

    [Fact]
    public async Task T1_a_session_survives_a_second_host_on_the_same_database()
    {
        string cookie;
        using (var a = Host())
        {
            var ca = a.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false, AllowAutoRedirect = false });
            cookie = await SignIn(ca);
        }

        // A brand new host process would mint its own key ring from a filesystem that no longer exists.
        using var b = Host();
        var cb = b.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false, AllowAutoRedirect = false });
        var req = new HttpRequestMessage(HttpMethod.Get, "/");
        req.Headers.Add("Cookie", cookie);
        var r = await cb.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.DoesNotContain("name=\"company\"", await r.Content.ReadAsStringAsync()); // not the login form
    }

    [Fact]
    public async Task T2_the_key_ring_is_a_row_in_the_database()
    {
        using (var a = Host())
        {
            var ca = a.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false, AllowAutoRedirect = false });
            await SignIn(ca);
        }

        await using var conn = new NpgsqlConnection(_f.Db.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "select count(*), min(length(xml)) from data_protection_keys";
        await using var r = await cmd.ExecuteReaderAsync();
        Assert.True(await r.ReadAsync());
        Assert.True(r.GetInt64(0) >= 1, "the key ring table should hold at least one key");
        Assert.True(r.GetInt32(1) > 100, "the stored key should be the full XML element");
    }
}
