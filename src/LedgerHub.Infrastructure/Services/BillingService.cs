using LedgerHub.Domain.Audit;
using LedgerHub.Domain.Master;
using LedgerHub.Domain.Platform;
using LedgerHub.Infrastructure.Payments;
using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Services;

/// <summary>paid, failed, duplicate, bad-signature or unknown-reference.</summary>
public record BillingResult(string Outcome, BillingInvoice? Invoice = null);

/// <summary>
/// LH-082: subscription payments behind the provider interface. A callback is applied once per event id;
/// a failed payment moves the company past due and the lifecycle grace days then decide suspension.
/// </summary>
public class BillingService : TenantService
{
    private readonly IPaymentProvider _provider;
    public BillingService(TenantDbFactory f, Guid tenantId, IPaymentProvider provider, Guid? userId = null)
        : base(f, tenantId, userId) => _provider = provider;

    public IPaymentProvider Provider => _provider;

    /// <summary>A plan's price is platform data (setting billing.price.&lt;CODE&gt;), not code. Zero until the owner sets one.</summary>
    public async Task<decimal> PriceAsync(string planCode)
    {
        var raw = await new SubscriptionService(F).GetAsync("billing.price." + planCode);
        return decimal.TryParse(raw, System.Globalization.NumberStyles.Number,
            System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0m;
    }

    public async Task<CheckoutSession> StartAsync(Guid planId)
    {
        await using var db = Db();
        var plan = await db.Plans.FirstOrDefaultAsync(p => p.Id == planId)
                   ?? throw new DomainRuleException("That plan does not exist.");
        var amount = await PriceAsync(plan.Code);
        var session = await _provider.CreateCheckoutAsync(TenantId, plan.Code, amount, "EGP", "/Billing");
        db.BillingInvoices.Add(new BillingInvoice
        {
            TenantId = TenantId, Reference = session.Reference, PlanId = plan.Id, PlanCode = plan.Code,
            Amount = amount, Provider = _provider.Name
        });
        db.AuditEntries.Add(new AuditEntry
        {
            TenantId = TenantId, Action = "billing.checkout", Entity = "BillingInvoice", EntityId = session.Reference,
            After = System.Text.Json.JsonSerializer.Serialize(new { plan = plan.Code, amount })
        });
        await db.SaveChangesAsync();
        return session;
    }

    public async Task<List<BillingInvoice>> InvoicesAsync()
    {
        await using var db = Db();
        return await db.BillingInvoices.AsNoTracking().OrderByDescending(i => i.CreatedUtc).Take(50).ToListAsync();
    }

    public async Task<BillingInvoice?> InvoiceAsync(string reference)
    {
        await using var db = Db();
        return await db.BillingInvoices.AsNoTracking().FirstOrDefaultAsync(i => i.Reference == reference);
    }

    /// <summary>
    /// Applies one provider callback. The event id is stored first and is unique per company and provider, so a
    /// repeated webhook settles nothing twice.
    /// </summary>
    public async Task<BillingResult> NotifyAsync(string rawBody, string signature)
    {
        var n = _provider.ReadNotification(rawBody, signature);
        if (n == null) return new BillingResult("bad-signature");

        await using var db = Db();
        if (await db.PaymentEvents.AnyAsync(e => e.Provider == _provider.Name && e.EventId == n.EventId))
            return new BillingResult("duplicate", await db.BillingInvoices.AsNoTracking()
                .FirstOrDefaultAsync(i => i.Reference == n.Reference));

        var inv = await db.BillingInvoices.FirstOrDefaultAsync(i => i.Reference == n.Reference);
        if (inv == null) return new BillingResult("unknown-reference");

        db.PaymentEvents.Add(new PaymentEvent
        {
            TenantId = TenantId, Provider = _provider.Name, EventId = n.EventId, Kind = n.Kind,
            Reference = n.Reference, Payload = rawBody
        });

        if (n.Kind == PaymentKinds.Succeeded)
        {
            inv.Status = "Paid";
            inv.SettledUtc = DateTime.UtcNow;
            inv.FailureReason = null;
        }
        else if (n.Kind == PaymentKinds.Failed)
        {
            inv.Status = "Failed";
            inv.SettledUtc = DateTime.UtcNow;
            inv.FailureReason = "The provider reported the payment as failed.";
        }
        db.AuditEntries.Add(new AuditEntry
        {
            TenantId = TenantId, Action = "billing." + n.Kind, Entity = "BillingInvoice", EntityId = n.Reference,
            After = System.Text.Json.JsonSerializer.Serialize(new { n.EventId, n.Amount })
        });
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // A concurrent copy of the same callback got there first: still a duplicate, nothing settled twice.
            return new BillingResult("duplicate");
        }

        if (inv.Status == "Paid")
        {
            if (inv.PlanId is { } planId) await new PlatformService(F).ChangePlanAsync(TenantId, planId);
            await new SubscriptionService(F).ActivateAsync(TenantId);
        }
        else if (inv.Status == "Failed")
        {
            await new SubscriptionService(F).MarkPastDueAsync(TenantId);
        }
        return new BillingResult(inv.Status == "Paid" ? "paid" : "failed", inv);
    }
}
