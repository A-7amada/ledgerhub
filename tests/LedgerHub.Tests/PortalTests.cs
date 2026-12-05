using LedgerHub.Domain.Master;
using LedgerHub.Domain.Workforce;
using LedgerHub.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-070 worker portal
public class PortalTests
{
    static readonly DateOnly D = new(2026, 12, 10);

    private static async Task<(S2Fixture f, Guid t, Guid u1, Guid u2, Guid e1, Guid e2)> Setup()
    {
        var f = new S2Fixture(); var (t, admin, role) = await f.Company();
        var u1 = await f.User(t, "worker1", role);
        var u2 = await f.User(t, "worker2", role);
        var es = new EmployeeService(f.Factory, t, new FieldCrypto(new byte[32]));
        var e1 = await es.AddAsync("E1", "عامل", "Worker One", null, null, new DateOnly(2026, 1, 1), 8000m);
        var e2 = await es.AddAsync("E2", "عامل", "Worker Two", null, null, new DateOnly(2026, 1, 1), 5000m);
        await using (var db = f.Factory.Create(t))
        {
            (await db.Employees.FirstAsync(x => x.Id == e1.Id)).UserId = u1;
            (await db.Employees.FirstAsync(x => x.Id == e2.Id)).UserId = u2;
            var run = new PayrollRun { TenantId = t, Year = 2026, Month = 11, Status = "Approved", PreparedBy = admin };
            db.PayrollRuns.Add(run);
            db.PayrollLines.Add(new PayrollLine { TenantId = t, RunId = run.Id, EmployeeId = e1.Id, Basic = 8000m, Gross = 8000m, Net = 7000m, Tax = 700m, Insurance = 300m });
            db.PayrollLines.Add(new PayrollLine { TenantId = t, RunId = run.Id, EmployeeId = e2.Id, Basic = 5000m, Gross = 5000m, Net = 4400m, Tax = 400m, Insurance = 200m });
            await db.SaveChangesAsync();
        }
        return (f, t, u1, u2, e1.Id, e2.Id);
    }

    [Fact]
    public async Task T1_a_worker_sees_only_their_own_payslips_and_punches()
    {
        var (f, t, u1, u2, e1, e2) = await Setup(); await using var _ = f;
        var portal = new PortalService(f.Factory, t);
        await using (var db = f.Factory.Create(t))
        {
            db.Punches.Add(new Punch { TenantId = t, EmployeeId = e1, AtUtc = new DateTime(2026, 12, 10, 7, 0, 0, DateTimeKind.Utc) });
            db.Punches.Add(new Punch { TenantId = t, EmployeeId = e2, AtUtc = new DateTime(2026, 12, 10, 8, 0, 0, DateTimeKind.Utc) });
            await db.SaveChangesAsync();
        }

        var mine = Assert.Single(await portal.MyPayslipsAsync(u1));
        Assert.Equal(2026, mine.Year); Assert.Equal(11, mine.Month); Assert.Equal(7000m, mine.Net); Assert.Equal(8000m, mine.Gross);
        Assert.Equal(4400m, Assert.Single(await portal.MyPayslipsAsync(u2)).Net);

        var punches = await portal.MyPunchesAsync(u1, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31));
        Assert.Equal(e1, Assert.Single(punches).EmployeeId);
        Assert.Equal("Worker One", (await portal.MeAsync(u1)).NameEn);
    }

    [Fact]
    public async Task T2_a_worker_leave_request_enters_the_approval_chain()
    {
        var (f, t, u1, _, e1, _) = await Setup(); await using var _ = f;
        var leave = new LeaveService(f.Factory, t);
        var lt = await leave.AddTypeAsync("ANNUAL", "Annual", 21m, 5m);
        await leave.AccrueAsync(e1, lt.Id, 2026);
        await using (var db = f.Factory.Create(t))
        {
            var role = (await db.Users.FirstAsync(u => u.UserName == "worker1")).RoleId!.Value;
            await new ApprovalService(f.Factory, t).AddChainAsync("leave", 0, null, (1, role, null));
        }

        var portal = new PortalService(f.Factory, t);
        Assert.Equal(21m, await portal.MyBalanceAsync(u1, lt.Id));
        var r = await portal.RequestLeaveAsync(u1, lt.Id, D, D.AddDays(2));
        Assert.Equal("Pending", r.Status);
        Assert.NotNull(r.ApprovalRequestId);
        Assert.Equal(3m, r.Days);
        Assert.Equal("Pending", Assert.Single(await portal.MyLeavesAsync(u1)).Status);

        var over = await Assert.ThrowsAsync<DomainRuleException>(() => portal.RequestLeaveAsync(u1, lt.Id, D, D.AddDays(30)));
        Assert.Contains("Insufficient leave balance", over.Message);

        await using var db2 = f.Factory.Create(t);
        Assert.Equal("leave", (await db2.ApprovalRequests.FirstAsync()).DocType);
    }

    [Fact]
    public async Task T3_an_unlinked_sign_in_gets_a_clear_message()
    {
        var (f, t, _, _, _, _) = await Setup(); await using var _ = f;
        var stranger = await f.User(t, "stranger", null);
        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => new PortalService(f.Factory, t).MyPayslipsAsync(stranger));
        Assert.Contains("not linked to an employee record", ex.Message);
    }
}
