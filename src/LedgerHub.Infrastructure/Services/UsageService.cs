using LedgerHub.Domain.Tenancy;
using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Services;

/// <summary>
/// LH-085: what a company actually used in a period, counted from the rows it wrote, plus what the platform
/// invoiced it and what it paid. The platform billing view reads this.
/// </summary>
public record TenantUsage(
    Guid TenantId,
    string Company,
    string ShortName,
    string PlanCode,
    TenantStatus Status,
    int Users,
    int Employees,
    int Invoices,
    int Journals,
    decimal Invoiced,
    decimal Paid,
    DateTime From,
    DateTime To);

public class UsageService
{
    private readonly TenantDbFactory _f;

    public UsageService(TenantDbFactory f) => _f = f;

    public async Task<TenantUsage> ForAsync(Tenant t, string planCode, DateTime from, DateTime to)
    {
        var firstDay = DateOnly.FromDateTime(from);
        var lastDay = DateOnly.FromDateTime(to);
        await using var db = _f.Create(t.Id);
        return new TenantUsage(
            t.Id, t.Name, t.ShortName, planCode, t.Status,
            Users: await db.Users.CountAsync(),
            Employees: await db.Employees.CountAsync(),
            Invoices: await db.SalesInvoices.CountAsync(i => i.Date >= firstDay && i.Date < lastDay),
            Journals: await db.Journals.CountAsync(j => j.PostedUtc >= from && j.PostedUtc < to),
            Invoiced: await db.BillingInvoices
                .Where(b => b.CreatedUtc >= from && b.CreatedUtc < to)
                .SumAsync(b => (decimal?)b.Amount) ?? 0m,
            Paid: await db.BillingInvoices
                .Where(b => b.Status == "Paid" && b.SettledUtc >= from && b.SettledUtc < to)
                .SumAsync(b => (decimal?)b.Amount) ?? 0m,
            From: from,
            To: to);
    }

    /// <summary>Every company on the platform, oldest first, with its usage for the period.</summary>
    public async Task<List<TenantUsage>> AllAsync(DateTime from, DateTime to)
    {
        await using var db = _f.Create(null, asAppRole: false);
        var plans = await db.Plans.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Code);
        var tenants = await db.Tenants.AsNoTracking().OrderBy(t => t.CreatedUtc).ToListAsync();
        var rows = new List<TenantUsage>();
        foreach (var t in tenants)
            rows.Add(await ForAsync(t, t.PlanId is { } id && plans.TryGetValue(id, out var code) ? code : "", from, to));
        return rows;
    }

    /// <summary>The calendar month that holds the given instant, as a half-open UTC range.</summary>
    public static (DateTime From, DateTime To) MonthOf(DateTime at)
    {
        var start = new DateTime(at.Year, at.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        return (start, start.AddMonths(1));
    }
}
