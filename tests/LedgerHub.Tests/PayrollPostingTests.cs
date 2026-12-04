using LedgerHub.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

public class PayrollPostingTests
{
    private static async Task<(S4Fixture f, Guid t, Guid run, Guid ccA, Guid ccB)> Setup()
    {
        var f = new S4Fixture(); var (t, admin, _) = await f.Company();
        var boss = await f.User(t, "boss", null);
        var org = new OrganizationService(f.Factory, t);
        var a = await org.AddCostCentreAsync("A", "أ", "A"); var b = await org.AddCostCentreAsync("B", "ب", "B");
        var es = f.Emp(t);
        var e1 = await es.AddAsync("E1", "أ", "A", null, null, new DateOnly(2026, 1, 1), 8000m);
        var e2 = await es.AddAsync("E2", "ب", "B", null, null, new DateOnly(2026, 1, 1), 6000m);
        await es.AssignAsync(e1.Id, a.Id, new DateOnly(2026, 1, 1)); await es.AssignAsync(e2.Id, b.Id, new DateOnly(2026, 1, 1));
        var pay = new PayrollService(f.Factory, t);
        var run = await pay.PrepareAsync(2026, 12, admin);
        await pay.ApproveAsync(run.Id, boss);
        return (f, t, run.Id, a.Id, b.Id);
    }

    [Fact]
    public async Task T1_posts_one_balanced_journal_by_cost_centre()
    {
        var (f, t, run, a, b) = await Setup(); await using var _ = f;
        var j = await new PayrollService(f.Factory, t).PostToLedgerAsync(run);
        await using var db = f.Factory.Create(t);
        var lines = await db.JournalLines.Where(l => l.JournalId == j.Id).ToListAsync();
        Assert.Equal(lines.Sum(l => l.Debit), lines.Sum(l => l.Credit));
        Assert.Contains(lines, l => l.CostCentreId == a && l.Debit > 0);
        Assert.Contains(lines, l => l.CostCentreId == b && l.Debit > 0);
        Assert.Equal(new DateOnly(2026, 12, 31), j.Date);
        Assert.Equal(1, await db.Journals.CountAsync(x => x.SourceType == "PayrollRun"));
    }

    [Fact]
    public async Task T2_replay_does_not_duplicate()
    {
        var (f, t, run, _, _) = await Setup(); await using var _f = f;
        var p = new PayrollService(f.Factory, t);
        var j1 = await p.PostToLedgerAsync(run); var j2 = await p.PostToLedgerAsync(run);
        Assert.Equal(j1.Id, j2.Id);
        await using var db = f.Factory.Create(t);
        Assert.Equal(1, await db.Journals.CountAsync(x => x.SourceType == "PayrollRun"));
    }

    [Fact]
    public async Task T3_closed_period_is_rejected_and_unapproved_run_is_rejected()
    {
        var (f, t, run, _, _) = await Setup(); await using var _f = f;
        await new LedgerService(f.Factory, t).ClosePeriodAsync(2026, 12);
        await Assert.ThrowsAsync<LedgerHub.Domain.Master.DomainRuleException>(() => new PayrollService(f.Factory, t).PostToLedgerAsync(run));
        var draft = await new PayrollService(f.Factory, t).PrepareAsync(2026, 11, Guid.NewGuid());
        await Assert.ThrowsAsync<LedgerHub.Domain.Master.DomainRuleException>(() => new PayrollService(f.Factory, t).PostToLedgerAsync(draft.Id));
    }

    [Fact]
    public async Task Reversal_nets_to_zero_and_allows_reposting()
    {
        var (f, t, run, _, _) = await Setup(); await using var _f = f;
        var p = new PayrollService(f.Factory, t);
        await p.PostToLedgerAsync(run);
        await p.ReverseLedgerPostingAsync(run, "wrong month");
        var tb = await new ReportService(f.Factory, t).TrialBalanceAsync(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31));
        Assert.All(tb, r => Assert.Equal(0m, r.Debit - r.Credit));
        var again = await p.PostToLedgerAsync(run);
        Assert.NotNull(again);
    }

    [Fact]
    public async Task LH045_T1_labour_cost_equals_journal_expense_T2_filter_by_cost_centre()
    {
        var (f, t, run, a, b) = await Setup(); await using var _f = f;
        var j = await new PayrollService(f.Factory, t).PostToLedgerAsync(run);
        var all = await new LabourCostService(f.Factory, t).ReportAsync(2026, 12, 2026, 12);
        await using var db = f.Factory.Create(t);
        var expense = await (from jl in db.JournalLines join ac in db.Accounts on jl.AccountId equals ac.Id
                             where jl.JournalId == j.Id && ac.Code == "5000" select jl.Debit).SumAsync();
        Assert.Equal(expense, all.Sum(r => r.Total));
        Assert.Equal(2, all.Count);
        var onlyA = await new LabourCostService(f.Factory, t).ReportAsync(2026, 12, 2026, 12, a);
        Assert.Single(onlyA);
        Assert.Equal(a, onlyA[0].CostCentreId);
        Assert.Empty(await new LabourCostService(f.Factory, t).ReportAsync(2027, 1, 2027, 3));
    }

    [Fact]
    public async Task Upgrade_adds_missing_accounts_per_company_even_when_another_company_has_them()
    {
        await using var f = new S4Fixture();
        var (a, _, _) = await f.Company("alpha"); var (b, _, _) = await f.Company("beta");
        await using (var db = f.Factory.Create(b, asAppRole: false))
        {
            db.Accounts.RemoveRange(db.Accounts.Where(x => x.TenantId == b && x.Code == "2110"));
            await db.SaveChangesAsync();
        }
        await new PlatformService(f.Factory).UpgradeCompanyAsync(b);
        await using var chk = f.Factory.Create(b, asAppRole: false);
        Assert.Equal(1, await chk.Accounts.CountAsync(x => x.TenantId == b && x.Code == "2110"));
        Assert.Equal(1, await chk.Accounts.CountAsync(x => x.TenantId == a && x.Code == "2110"));
    }
}
