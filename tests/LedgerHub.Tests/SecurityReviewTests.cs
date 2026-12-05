using System.Diagnostics;
using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace LedgerHub.Tests;

// LH-091 security review: the CI gates exist and bite, the review covers the ten OWASP categories, and the app
// still sends the headers the review claims.
[Collection("env")]
public class SecurityReviewTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _app;
    public SecurityReviewTests(WebApplicationFactory<Program> app) => _app = app;

    private static string RepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "LedgerHub.sln"))) d = d.Parent;
        return d!.FullName;
    }

    private static int RunScan(string dir)
    {
        var root = RepoRoot();
        var psi = new ProcessStartInfo("bash", $"\"{Path.Combine(root, "tools/ci/secrets-scan.sh")}\" \"{dir}\"")
        { RedirectStandardOutput = true, RedirectStandardError = true };
        using var p = Process.Start(psi)!;
        p.WaitForExit(30_000);
        return p.ExitCode;
    }

    [Fact]
    public void T1_ci_runs_both_scans_and_the_secrets_scan_catches_a_credential()
    {
        var root = RepoRoot();
        var ci = File.ReadAllText(Path.Combine(root, ".github", "workflows", "ci.yml"));
        Assert.Contains("dotnet list package --vulnerable", ci);
        Assert.Contains("tools/ci/secrets-scan.sh", ci);
        Assert.Contains("dotnet test", ci);

        Assert.Equal(0, RunScan(root));

        var dir = Directory.CreateTempSubdirectory("lh-scan-");
        try
        {
            File.WriteAllText(Path.Combine(dir.FullName, "bad.json"), "{ \"api_key\": \"sk_live_ABCDEFGHIJKLMNOPQRSTUV\" }");
            Assert.NotEqual(0, RunScan(dir.FullName));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task T2_the_review_covers_the_ten_categories_and_the_site_sends_the_headers()
    {
        var doc = File.ReadAllText(Path.Combine(RepoRoot(), "docs", "security", "OWASP-CHECKLIST.md"));
        foreach (var c in new[] { "A01", "A02", "A03", "A04", "A05", "A06", "A07", "A08", "A09", "A10" })
            Assert.Contains(c, doc);

        var res = await _app.CreateClient().GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("SAMEORIGIN", res.Headers.GetValues("X-Frame-Options").First());
        Assert.Contains("nosniff", res.Headers.GetValues("X-Content-Type-Options").First());
    }
}
