using LedgerHub.Domain.Master;
using LedgerHub.Domain.Workforce;
using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Services;

/// <summary>One payslip as a worker sees it.</summary>
public record PayslipRow(int Year, int Month, string RunStatus, decimal Basic, decimal Allowances, decimal Overtime,
    decimal Gross, decimal Insurance, decimal Tax, decimal LoanDeduction, decimal Net);

/// <summary>
/// LH-070 self-service: everything here is scoped to the employee record the signed-in user is linked to, so a worker
/// can only ever read their own payslips, punches and leave.
/// </summary>
public class PortalService : TenantService
{
    public PortalService(TenantDbFactory f, Guid t, Guid? u = null) : base(f, t, u) { }

    public async Task<Employee> MeAsync(Guid userId)
    {
        await using var db = Db();
        var me = await db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.UserId == userId);
        return me ?? throw new DomainRuleException("Your sign-in is not linked to an employee record yet. Ask your administrator to link it.");
    }

    public async Task<List<PayslipRow>> MyPayslipsAsync(Guid userId)
    {
        var me = await MeAsync(userId);
        await using var db = Db();
        var lines = await db.PayrollLines.AsNoTracking().Where(l => l.EmployeeId == me.Id).ToListAsync();
        var runIds = lines.Select(l => l.RunId).Distinct().ToList();
        var runs = await db.PayrollRuns.AsNoTracking().Where(r => runIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id);
        return lines
            .Where(l => runs.ContainsKey(l.RunId))
            .Select(l =>
            {
                var r = runs[l.RunId];
                return new PayslipRow(r.Year, r.Month, r.Status, l.Basic, l.Allowances, l.Overtime, l.Gross, l.Insurance, l.Tax, l.LoanDeduction, l.Net);
            })
            .OrderByDescending(p => p.Year).ThenByDescending(p => p.Month)
            .ToList();
    }

    public async Task<List<Punch>> MyPunchesAsync(Guid userId, DateOnly from, DateOnly to)
    {
        var me = await MeAsync(userId);
        var start = from.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var end = to.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        await using var db = Db();
        return await db.Punches.AsNoTracking()
            .Where(p => p.EmployeeId == me.Id && p.AtUtc >= start && p.AtUtc < end)
            .OrderByDescending(p => p.AtUtc).Take(100).ToListAsync();
    }

    public async Task<List<LeaveRequest>> MyLeavesAsync(Guid userId)
    {
        var me = await MeAsync(userId);
        await using var db = Db();
        return await db.LeaveRequests.AsNoTracking().Where(l => l.EmployeeId == me.Id)
            .OrderByDescending(l => l.From).Take(50).ToListAsync();
    }

    public async Task<decimal> MyBalanceAsync(Guid userId, Guid typeId)
        => await new LeaveService(F, TenantId, UserId).BalanceAsync((await MeAsync(userId)).Id, typeId);

    /// <summary>A worker's own leave request: it goes into the same approval chain as one entered by HR.</summary>
    public async Task<LeaveRequest> RequestLeaveAsync(Guid userId, Guid typeId, DateOnly from, DateOnly to)
    {
        var me = await MeAsync(userId);
        return await new LeaveService(F, TenantId, UserId).RequestAsync(me.Id, typeId, from, to, userId);
    }
}
