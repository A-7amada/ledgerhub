using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Services;

/// <summary>
/// LH-090: the load-test seeder. It writes draft sales invoices straight into the company's books with one
/// server-side statement, so a big data set can be loaded without pushing 100k rows through the request pipeline.
/// It is a platform-operator action, never something a company can call for itself.
/// </summary>
public class LoadSeedService
{
    private readonly TenantDbFactory _f;

    public LoadSeedService(TenantDbFactory f) => _f = f;

    public const int MaxPerCall = 100_000;

    public async Task<int> SeedInvoicesAsync(Guid tenantId, int count)
    {
        if (count <= 0 || count > MaxPerCall)
            throw new DomainRuleException($"Ask for between 1 and {MaxPerCall} invoices in one call.");
        await using var db = _f.Create(tenantId);
        var customer = await db.Parties.AsNoTracking().FirstOrDefaultAsync(p => p.Kind == "Customer")
                       ?? throw new DomainRuleException("This company has no customer to bill, so there is nothing to seed against.");
        var prefix = "LOAD-" + DateTime.UtcNow.ToString("HHmmss") + "-";
        var customerId = customer.Id;
        await db.Database.ExecuteSqlInterpolatedAsync($@"
INSERT INTO sales_invoices (id, tenant_id, number, customer_id, date, currency_code, rate, net, tax, total, status)
SELECT gen_random_uuid(), {tenantId}, {prefix} || g, {customerId}, CURRENT_DATE, 'EGP', 1, 100, 14, 114, 'Draft'
FROM generate_series(1, {count}) AS g");
        return count;
    }

    /// <summary>How many sales invoices the company holds, for the report and the check after a seed.</summary>
    public async Task<int> CountInvoicesAsync(Guid tenantId)
    {
        await using var db = _f.Create(tenantId);
        return await db.SalesInvoices.CountAsync();
    }
}
