using LedgerHub.Domain.Platform;
using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Services;

/// <summary>
/// LH-080: a company only gets the modules its plan includes. A company with no plan assigned is not
/// restricted, so existing companies keep working until the owner puts them on a plan.
/// </summary>
public class EntitlementService : TenantService
{
    public EntitlementService(TenantDbFactory f, Guid t, Guid? u = null) : base(f, t, u) { }

    public async Task<PlanFeatures> FeaturesAsync()
    {
        await using var db = F.Create(null, asAppRole: false);
        var planId = await db.Tenants.AsNoTracking().Where(t => t.Id == TenantId).Select(t => t.PlanId).FirstOrDefaultAsync();
        if (planId == null) return PlanFeatures.All;
        var features = await db.Plans.AsNoTracking().Where(p => p.Id == planId).Select(p => (int?)p.Features).FirstOrDefaultAsync();
        return features == null ? PlanFeatures.All : (PlanFeatures)features.Value;
    }

    public async Task<bool> HasAsync(PlanFeatures feature) => (await FeaturesAsync() & feature) == feature;

    /// <summary>The plan a company is on, or null when it has none.</summary>
    public async Task<Plan?> PlanAsync()
    {
        await using var db = F.Create(null, asAppRole: false);
        var planId = await db.Tenants.AsNoTracking().Where(t => t.Id == TenantId).Select(t => t.PlanId).FirstOrDefaultAsync();
        return planId == null ? null : await db.Plans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == planId);
    }
}
