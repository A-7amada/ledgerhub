using System.Net;
using LedgerHub.Domain.Identity;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-093 the metrics endpoint: job series in Prometheus text, and only for platform operators.
[Collection("env")]
public class MetricsTests : IAsyncLifetime
{
    private S2Fixture _f = null!; private WebApplicationFactory<Program> _app = null!; private Guid _t;

    public async Task InitializeAsync()
    {
        _f = new S2Fixture();
        (_t, _, _) = await _f.Company("acme");
        await using (var db = _f.Factory.Create(_t))
        {
            var viewer = await db.Roles.FirstAsync(r => r.Name == "Viewer");
            db.Users.Add(new AppUser { TenantId = _t, UserName = "viewer", Email = "v@x.com", RoleId = viewer.Id, PasswordHash = PasswordHasher.Hash("Viewer-pass-1") });
            db.Jobs.Add(new LedgerHub.Domain.Workflow.Job { TenantId = _t, Type = "test", Status = LedgerHub.Domain.Workflow.JobStatus.Pending, CreatedUtc = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        await new SubscriptionService(_f.Factory).SetAsync(SubscriptionService.OperatorEmailsKey, "a@x.com");
        _app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:Default", _f.Db.ConnectionString));
    }

    public async Task DisposeAsync() { _app.Dispose(); await _f.DisposeAsync(); }

    private async Task<HttpClient> Login(string user, string pass)
    {
        var c = _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        var r = await c.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string> { ["company"] = "acme", ["userName"] = user, ["password"] = pass }));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return c;
    }

    [Fact]
    public async Task T1_metrics_endpoint_exposes_the_job_series()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _app.CreateClient().GetAsync("/metrics")).StatusCode);

        var v = await Login("viewer", "Viewer-pass-1");
        Assert.Equal(HttpStatusCode.Forbidden, (await v.GetAsync("/metrics")).StatusCode);

        var c = await Login("admin", "Right-pass-1");
        var res = await c.GetAsync("/metrics");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var text = await res.Content.ReadAsStringAsync();
        Assert.Contains("# TYPE ledgerhub_jobs gauge", text);
        Assert.Contains("ledgerhub_jobs{status=\"Pending\"} 1", text);
        Assert.Contains("ledgerhub_jobs{status=\"DeadLetter\"} 0", text);
        Assert.Contains("ledgerhub_outbox_events{window=\"24h\"}", text);
        Assert.Contains("ledgerhub_uptime_seconds", text);
        Assert.Contains("ledgerhub_companies{state=\"Active\"}", text);
    }
}
