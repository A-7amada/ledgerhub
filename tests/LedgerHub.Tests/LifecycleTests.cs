using System.Net;
using LedgerHub.Domain.Tenancy;
using LedgerHub.Infrastructure.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace LedgerHub.Tests;

// LH-081 trial and lifecycle. T1 a trial that ends goes past due and then suspended after the grace days,
// T2 a suspended company can read but not write.
[Collection("env")]
public class LifecycleTests
{
    [Fact]
    public async Task T1_expiry_flips_state()
    {
        await using var f = new S2Fixture();
        var (t, _, _) = await f.Company("acme");
        var svc = new SubscriptionService(f.Factory);
        await svc.SetAsync(SubscriptionService.TrialDaysKey, "3");
        await svc.SetAsync(SubscriptionService.GraceDaysKey, "2");

        var start = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        var trial = await svc.StartTrialAsync(t, start);
        Assert.Equal(TenantStatus.Trial, trial.Status);
        Assert.Equal(start.AddDays(3), trial.TrialEndsUtc);
        Assert.False(trial.ReadOnly);

        // day 2: still inside the trial
        var day2 = await svc.SweepAsync(start.AddDays(2));
        Assert.Equal(0, day2.PastDue);
        Assert.Equal(TenantStatus.Trial, (await svc.GetAsync(t, start.AddDays(2))).Status);

        // day 4: the trial ended, so the company is past due and still writable
        var day4 = await svc.SweepAsync(start.AddDays(4));
        Assert.True(day4.PastDue >= 1);
        var pastDue = await svc.GetAsync(t, start.AddDays(4));
        Assert.Equal(TenantStatus.PastDue, pastDue.Status);
        Assert.False(pastDue.ReadOnly);
        Assert.Equal(start.AddDays(3), pastDue.PastDueSinceUtc);

        // day 7: two grace days are gone, so the company is suspended and read-only
        var day7 = await svc.SweepAsync(start.AddDays(7));
        Assert.True(day7.Suspended >= 1);
        var suspended = await svc.GetAsync(t, start.AddDays(7));
        Assert.Equal(TenantStatus.Suspended, suspended.Status);
        Assert.True(suspended.ReadOnly);

        // paying brings it back to active
        await svc.ActivateAsync(t, start.AddDays(8));
        var active = await svc.GetAsync(t, start.AddDays(8));
        Assert.Equal(TenantStatus.Active, active.Status);
        Assert.False(active.ReadOnly);
        Assert.Null(active.TrialEndsUtc);
    }

    [Fact]
    public async Task T2_suspended_is_read_only()
    {
        await using var f = new S2Fixture();
        var (t, _, _) = await f.Company("acme");
        var svc = new SubscriptionService(f.Factory);

        using var app = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:Default", f.Db.ConnectionString));
        var c = app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.OK, (await c.PostAsync("/Account/Login", new FormUrlEncodedContent(
            new Dictionary<string, string> { ["company"] = "acme", ["userName"] = "admin", ["password"] = "Right-pass-1" }))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/Sales")).StatusCode);

        await svc.SuspendAsync(t, "No payment after the grace days.");

        // reads still work, and the company sees why it is read-only
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/Sales")).StatusCode);
        var admin = await c.GetStringAsync("/Admin");
        Assert.Contains("read-only", admin);

        // the admin has the permission, so a refused write can only be the lifecycle block
        var close = await c.PostAsync("/Finance/ClosePeriod", new FormUrlEncodedContent(
            new Dictionary<string, string> { ["year"] = "2026", ["month"] = "11" }));
        Assert.Equal(HttpStatusCode.Forbidden, close.StatusCode);
        Assert.Contains("read-only", await close.Content.ReadAsStringAsync());

        // signing in again is refused while suspended
        using var fresh = app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Unauthorized, (await fresh.PostAsync("/Account/Login", new FormUrlEncodedContent(
            new Dictionary<string, string> { ["company"] = "acme", ["userName"] = "admin", ["password"] = "Right-pass-1" }))).StatusCode);

        // reactivating restores writes: the same post now closes the period
        await svc.ActivateAsync(t);
        var again = await c.PostAsync("/Finance/ClosePeriod", new FormUrlEncodedContent(
            new Dictionary<string, string> { ["year"] = "2026", ["month"] = "11" }));
        Assert.NotEqual(HttpStatusCode.Forbidden, again.StatusCode);
    }
}
