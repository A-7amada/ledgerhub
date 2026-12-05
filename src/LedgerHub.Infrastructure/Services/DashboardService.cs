using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Services;

/// <summary>LH-073: the money cards a dashboard shows. Every number is an aggregate over the same rows the reports read.</summary>
public record DashboardMoney(decimal Revenue, decimal Expenses, decimal NetIncome, decimal Receivables, decimal Payables);

/// <summary>LH-073: the people cards a dashboard shows.</summary>
public record DashboardPeople(int Headcount, int LeaveAwaiting);

/// <summary>LH-073: what one dashboard request shows. A card is null when the signed-in user holds no permission for it.</summary>
public record DashboardCards(DashboardMoney? Money, DashboardPeople? People, DateOnly From, DateOnly To);

public class DashboardService : TenantService
{
    public DashboardService(TenantDbFactory f, Guid tenantId, Guid? userId = null) : base(f, tenantId, userId) { }

    /// <summary>The profit and loss cards for a period, plus what is still owed to us and by us.</summary>
    public async Task<DashboardMoney> MoneyAsync(DateOnly start, DateOnly end)
    {
        var (revenue, expenses, net) = await new ReportService(F, TenantId, UserId).IncomeStatementAsync(start, end);

        await using var db = Db();
        // Receivables: what the posted invoices still owe after the receipts allocated to them. Aggregate, not a loop.
        var invoiced = await db.SalesInvoices.Where(i => i.Status == "Posted").SumAsync(i => i.Total);
        var allocated = await db.ReceiptAllocations
            .Where(a => db.SalesInvoices.Any(i => i.Id == a.InvoiceId && i.Status == "Posted"))
            .SumAsync(a => a.Amount);
        // Payables: the posted bills' payable less what has been paid to suppliers.
        var billed = await db.SupplierBills.SumAsync(b => b.Payable);
        var paid = await db.SupplierPayments.SumAsync(p => p.Amount);

        return new DashboardMoney(revenue, expenses, net, invoiced - allocated, billed - paid);
    }

    /// <summary>Headcount and the leave requests still waiting on somebody.</summary>
    public async Task<DashboardPeople> PeopleAsync()
    {
        await using var db = Db();
        var headcount = await db.Employees.CountAsync(e => e.TerminationDate == null);
        var leave = await db.LeaveRequests.CountAsync(l => l.Status == "Pending");
        return new DashboardPeople(headcount, leave);
    }
}
