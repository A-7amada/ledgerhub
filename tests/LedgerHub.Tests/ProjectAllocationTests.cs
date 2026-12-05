using LedgerHub.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-097: payroll cost split across projects by dated shares.
public class ProjectAllocationTests
{
    private static async Task<(S4Fixture f, Guid t, Guid run, Guid e1, Guid p1, Guid p2)> Setup()
    {
        var f = new S4Fixture(); var (t, admin, _) = await f.Company();
        var boss = await f.User(t, "boss", null);
        var es = f.Emp(t);
        var e1 = await es.AddAsync("E1", "أ", "A", null, null, new DateOnly(2026, 1, 1), 9000m);
        var e2 = await es.AddAsync("E2", "ب", "B", null, null, new DateOnly(2026, 1, 1), 6000m);
        var pay = new PayrollService(f.Factory, t);
        var run = await pay.PrepareAsync(2026, 12, admin);
        await pay.ApproveAsync(run.Id, boss);
        var ps = new ProjectService(f.Factory, t);
        var p1 = await ps.AddAsync("P1", "Project one");
        var p2 = await ps.AddAsync("P2", "Project two");
        await ps.AssignAsync(p1.Id, e1.Id, new DateOnly(2026, 12, 1), null, 60m);
        await ps.AssignAsync(p2.Id, e1.Id, new DateOnly(2026, 12, 1), null, 40m);
        _ = e2;
        return (f, t, run.Id, e1.Id, p1.Id, p2.Id);
    }

    [Fact]
    public async Task T1_split_sums_equal_the_run_totals()
    {
        var (f, t, run, e1, p1, p2) = await Setup(); await using var _f = f;
        var j = await new PayrollService(f.Factory, t).PostToLedgerAsync(run);
        await using var db = f.Factory.Create(t);
        var lines = await db.JournalLines.Where(l => l.JournalId == j.Id).ToListAsync();
        Assert.Equal(lines.Sum(l => l.Debit), lines.Sum(l => l.Credit));
        var payLines = await db.PayrollLines.Where(l => l.RunId == run).ToListAsync();
        var expected = payLines.Sum(l => l.Gross + l.EmployerInsurance);
        Assert.Equal(expected, lines.Sum(l => l.Debit));

        var e1Line = payLines.Single(l => l.EmployeeId == e1);
        var p1Debit = lines.Where(l => l.ProjectId == p1).Sum(l => l.Debit);
        var p2Debit = lines.Where(l => l.ProjectId == p2).Sum(l => l.Debit);
        Assert.Equal(Money.Round((e1Line.Gross + e1Line.EmployerInsurance) * 0.60m), p1Debit);
        Assert.Equal(Money.Round((e1Line.Gross + e1Line.EmployerInsurance) * 0.40m), p2Debit);
        Assert.Contains(lines, l => l.ProjectId == null && l.Debit > 0); // the unassigned worker stays unassigned
    }

    [Fact]
    public async Task T2_report_equals_the_ledger()
    {
        var (f, t, run, _, p1, _) = await Setup(); await using var _f = f;
        var j = await new PayrollService(f.Factory, t).PostToLedgerAsync(run);
        await using var db = f.Factory.Create(t);
        var ledger = await (from jl in db.JournalLines join ac in db.Accounts on jl.AccountId equals ac.Id
                            where jl.JournalId == j.Id && ac.Code == "5000" && jl.ProjectId == p1
                            select jl.Debit).SumAsync();
        var report = await new LabourCostService(f.Factory, t).ReportAsync(2026, 12, 2026, 12, null, p1);
        Assert.Single(report);
        Assert.Equal(ledger, report[0].Total);
        var all = await new LabourCostService(f.Factory, t).ReportAsync(2026, 12, 2026, 12);
        Assert.Equal(ledger + (await (from jl in db.JournalLines join ac in db.Accounts on jl.AccountId equals ac.Id
                                      where jl.JournalId == j.Id && ac.Code == "5000" && jl.ProjectId != p1
                                      select jl.Debit).SumAsync()), all.Sum(r => r.Total));
    }

    [Fact]
    public async Task T3_one_employee_on_two_projects_splits_by_share()
    {
        var (f, t, run, e1, p1, p2) = await Setup(); await using var _f = f;
        await using var db = f.Factory.Create(t);
        var line = await db.PayrollLines.FirstAsync(l => l.RunId == run && l.EmployeeId == e1);
        var assignments = await db.ProjectAssignments.Where(a => a.EmployeeId == e1).ToListAsync();
        var buckets = PayrollProjectSplit.Build(new[] { line }, assignments);
        Assert.Equal(2, buckets.Count);
        Assert.Equal(line.Gross, buckets.Sum(b => b.Gross));
        Assert.Equal(line.Net, buckets.Sum(b => b.Net));
        Assert.Equal(line.EmployerInsurance, buckets.Sum(b => b.EmployerInsurance));
        var b1 = buckets.Single(b => b.ProjectId == p1); var b2 = buckets.Single(b => b.ProjectId == p2);
        Assert.Equal(Money.Round(line.Gross * 0.6m), b1.Gross);
        Assert.Equal(Money.Round(line.Gross * 0.4m), b2.Gross);
    }
}
