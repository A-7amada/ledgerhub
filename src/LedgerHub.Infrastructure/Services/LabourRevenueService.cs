using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Services;

/// <summary>LH-075: one line of the labour-cost-against-revenue report.</summary>
public record LabourRevenueRow(string Code, string Name, decimal Revenue, decimal Labour, decimal Margin, decimal MarginPct);

/// <summary>LH-075. Labour cost against revenue, by project and by the cost centre the project belongs to. The labour comes from
/// the payroll split (E3) and the revenue from the posted invoices (E5), the same sources the project margin report reads.</summary>
public class LabourRevenueService : TenantService
{
    public LabourRevenueService(TenantDbFactory f, Guid tenantId, Guid? userId = null) : base(f, tenantId, userId) { }

    public async Task<List<LabourRevenueRow>> ByProjectAsync(DateOnly from, DateOnly to)
    {
        var rows = await new ProjectMarginService(F, TenantId, UserId).ReportAsync(from.Year, from.Month, to.Year, to.Month);
        return rows.Select(r => new LabourRevenueRow(r.Code, r.Name, r.Revenue, r.Labour, r.Margin, r.MarginPct)).ToList();
    }

    /// <summary>The same numbers rolled up by the cost centre each project belongs to; projects with none land in one Unassigned row.</summary>
    public async Task<List<LabourRevenueRow>> ByCostCentreAsync(DateOnly from, DateOnly to)
    {
        await using var db = Db();
        var projects = await db.Projects.AsNoTracking().ToListAsync();
        var centres = await db.CostCentres.AsNoTracking().ToListAsync();
        var rows = await new ProjectMarginService(F, TenantId, UserId).ReportAsync(from.Year, from.Month, to.Year, to.Month);
        var centreOf = projects.ToDictionary(p => p.Id, p => p.CostCentreId);

        var groups = rows
            .GroupBy(r => centreOf.TryGetValue(r.ProjectId, out var cc) ? cc : null)
            .ToList();

        var result = new List<LabourRevenueRow>();
        foreach (var centre in centres.OrderBy(c => c.Code))
        {
            var g = groups.FirstOrDefault(x => x.Key == centre.Id);
            var revenue = g?.Sum(x => x.Revenue) ?? 0m;
            var labour = g?.Sum(x => x.Labour) ?? 0m;
            result.Add(Row(centre.Code, centre.NameEn, revenue, labour));
        }
        var unassigned = groups.FirstOrDefault(x => x.Key == null);
        if (unassigned is not null)
            result.Add(Row("UNASSIGNED", "Unassigned", unassigned.Sum(x => x.Revenue), unassigned.Sum(x => x.Labour)));
        return result;
    }

    private static LabourRevenueRow Row(string code, string name, decimal revenue, decimal labour)
    {
        var margin = revenue - labour;
        var pct = revenue == 0 ? 0m : Money.Round(margin / revenue * 100m);
        return new LabourRevenueRow(code, name, Money.Round(revenue), Money.Round(labour), Money.Round(margin), pct);
    }
}
