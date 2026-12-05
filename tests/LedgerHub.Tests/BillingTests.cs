using LedgerHub.Domain.Tenancy;
using LedgerHub.Infrastructure.Payments;
using LedgerHub.Infrastructure.Services;
using Xunit;

namespace LedgerHub.Tests;

// LH-082 subscription payments behind the provider interface. T1 a repeated webhook settles nothing twice,
// T2 a failed payment moves the company past due and the grace days then suspend it.
[Collection("env")]
public class BillingTests
{
    [Fact]
    public async Task T1_duplicate_webhook_settles_once()
    {
        await using var f = new S2Fixture();
        var (t, _, _) = await f.Company("acme");
        var provider = new ManualPaymentProvider("test-key");
        var plan = await new PlatformService(f.Factory).AddPlanAsync("BUNDLE", "Bundle", 1, 50);
        var svc = new BillingService(f.Factory, t, provider);

        var session = await svc.StartAsync(plan.Id);
        var (body, sig) = provider.BuildCallback("evt-1", PaymentKinds.Succeeded, session.Reference, 500m);

        var first = await svc.NotifyAsync(body, sig);
        Assert.Equal("paid", first.Outcome);
        var second = await svc.NotifyAsync(body, sig);
        Assert.Equal("duplicate", second.Outcome);

        var invoices = await svc.InvoicesAsync();
        Assert.Single(invoices);
        Assert.Equal("Paid", invoices[0].Status);

        var sub = await new SubscriptionService(f.Factory).GetAsync(t);
        Assert.Equal(TenantStatus.Active, sub.Status);

        await using var db = f.Factory.Create(t);
        Assert.Equal(1, await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
            .CountAsync(db.PaymentEvents.Where(e => e.Provider == "manual" && e.EventId == "evt-1")));

        // an unsigned callback is not a payment
        var forged = await svc.NotifyAsync(body, "not-the-signature");
        Assert.Equal("bad-signature", forged.Outcome);
    }

    [Fact]
    public async Task T2_grace_period_after_a_failed_payment()
    {
        await using var f = new S2Fixture();
        var (t, _, _) = await f.Company("acme");
        var provider = new ManualPaymentProvider("test-key");
        var plan = await new PlatformService(f.Factory).AddPlanAsync("LEDGER", "Ledger", 1, 50);
        var svc = new BillingService(f.Factory, t, provider);
        var subs = new SubscriptionService(f.Factory);
        await subs.SetAsync(SubscriptionService.GraceDaysKey, "3");

        var session = await svc.StartAsync(plan.Id);
        var (body, sig) = provider.BuildCallback("evt-fail", PaymentKinds.Failed, session.Reference, 500m);
        var r = await svc.NotifyAsync(body, sig);
        Assert.Equal("failed", r.Outcome);

        var sub = await subs.GetAsync(t);
        Assert.Equal(TenantStatus.PastDue, sub.Status);
        Assert.False(sub.ReadOnly);

        var since = sub.PastDueSinceUtc!.Value;
        await subs.SweepAsync(since.AddDays(2));
        Assert.Equal(TenantStatus.PastDue, (await subs.GetAsync(t, since.AddDays(2))).Status);

        await subs.SweepAsync(since.AddDays(4));
        var suspended = await subs.GetAsync(t, since.AddDays(4));
        Assert.Equal(TenantStatus.Suspended, suspended.Status);
        Assert.True(suspended.ReadOnly);

        // paying after the suspension lifts it and puts the company on the plan it paid for
        var (okBody, okSig) = provider.BuildCallback("evt-ok", PaymentKinds.Succeeded, session.Reference, 500m);
        Assert.Equal("paid", (await svc.NotifyAsync(okBody, okSig)).Outcome);
        var after = await subs.GetAsync(t);
        Assert.Equal(TenantStatus.Active, after.Status);
        await using var db = f.Factory.Create(null, asAppRole: false);
        Assert.Equal(plan.Id, (await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
            .FirstAsync(db.Tenants.Where(x => x.Id == t))).PlanId);
    }

    [Fact]
    public async Task T3_billing_pages_render_and_pay_from_the_checkout_page()
    {
        await using var f = new S2Fixture();
        var (t, _, _) = await f.Company("acme");
        var plan = await new PlatformService(f.Factory).AddPlanAsync("LEDGER", "Ledger", 1, 50);
        using var app = new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program>()
            .WithWebHostBuilder(b => b.UseSetting("ConnectionStrings:Default", f.Db.ConnectionString));
        var c = app.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { HandleCookies = true, AllowAutoRedirect = false });
        Assert.Equal(System.Net.HttpStatusCode.OK, (await c.PostAsync("/Account/Login", new System.Net.Http.FormUrlEncodedContent(
            new Dictionary<string, string> { ["company"] = "acme", ["userName"] = "admin", ["password"] = "Right-pass-1" }))).StatusCode);

        Assert.Equal(System.Net.HttpStatusCode.OK, (await c.GetAsync("/Billing")).StatusCode);
        var sub = await c.PostAsync("/Billing/Subscribe", new System.Net.Http.FormUrlEncodedContent(
            new Dictionary<string, string> { ["planId"] = plan.Id.ToString() }));
        Assert.Equal(System.Net.HttpStatusCode.Redirect, sub.StatusCode);
        var checkoutUrl = sub.Headers.Location!.ToString();
        Assert.StartsWith("/Billing/Checkout/MAN-", checkoutUrl);

        Assert.Equal(System.Net.HttpStatusCode.OK, (await c.GetAsync(checkoutUrl)).StatusCode);
        var reference = checkoutUrl.Split('/').Last();
        var pay = await c.PostAsync("/Billing/CheckoutPay", new System.Net.Http.FormUrlEncodedContent(
            new Dictionary<string, string> { ["reference"] = reference, ["outcome"] = "pay" }));
        Assert.Equal(System.Net.HttpStatusCode.Redirect, pay.StatusCode);

        var after = System.Net.WebUtility.HtmlDecode(await c.GetStringAsync("/Billing"));
        Assert.Contains("Paid", after);
    }
}
