using LedgerHub.Domain.Finance;
using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Services;
using Xunit;

namespace LedgerHub.Tests;

// LH-101
public class BudgetTests
{
    private static async Task<(S2Fixture f, Guid t, BudgetService b, Guid cc)> Setup()
    {
        var f = new S2Fixture(); var (t, _, _) = await f.Company();
        var cc = (await new OrganizationService(f.Factory, t).AddCostCentreAsync("CC1", "مركز", "Centre one")).Id;
        return (f, t, new BudgetService(f.Factory, t), cc);
    }

    private static async Task Spend(S2Fixture f, Guid t, Guid cc, int month, decimal amount)
    {
        await new LedgerService(f.Factory, t).PostAsync(new DateOnly(2026, month, 10), $"Spend {month}",
            new[] { new PostingLine("5100", amount, 0, cc), new PostingLine("1000", 0, amount) });
    }

    [Fact]
    public async Task T1_the_report_ties_to_the_ledger_actuals()
    {
        var (f, t, b, cc) = await Setup(); await using var _ = f;
        for (var m = 1; m <= 12; m++) await b.SetAsync(cc, 2026, m, 1000m);
        await Spend(f, t, cc, 1, 600m);
        await Spend(f, t, cc, 2, 1200m);

        var r = await b.ReportAsync(2026);
        var jan = r.Rows.Single(x => x.Month == 1);
        var feb = r.Rows.Single(x => x.Month == 2);
        Assert.Equal(1000m, jan.Budget);
        Assert.Equal(600m, jan.Actual);
        Assert.Equal(400m, jan.Variance);
        Assert.Equal(1200m, feb.Actual);
        Assert.Equal(-200m, feb.Variance);
        Assert.Equal(12000m, r.TotalBudget);
        Assert.Equal(1800m, r.TotalActual);

        var tb = await new ReportService(f.Factory, t).TrialBalanceAsync(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31), cc);
        Assert.Equal(r.TotalActual, tb.Single(x => x.Code == "5100").Debit);
    }

    [Fact]
    public async Task T2_the_over_budget_flag_follows_the_threshold_and_never_blocks_by_default()
    {
        var (f, t, b, cc) = await Setup(); await using var _ = f;
        await b.SetAsync(cc, 2026, 1, 1000m);
        await Spend(f, t, cc, 1, 950m);
        var at100 = await b.ReportAsync(2026);
        Assert.False(at100.IsOver(at100.Rows.Single(x => x.Month == 1)));
        Assert.False(at100.Blocking);

        await b.SetWarnPercentAsync(90);
        var at90 = await b.ReportAsync(2026);
        Assert.True(at90.IsOver(at90.Rows.Single(x => x.Month == 1)));
        Assert.Equal(90, at90.WarnPercent);

        // The flag is a warning only: the ledger still takes the posting that passes the budget.
        await Spend(f, t, cc, 1, 100m);
        var after = await b.ReportAsync(2026);
        Assert.Equal(1050m, after.Rows.Single(x => x.Month == 1).Actual);
        Assert.False(after.Blocking);
    }

    [Fact]
    public async Task T3_budgets_are_per_company_editable_and_blank_when_missing()
    {
        var (f, t, b, cc) = await Setup(); await using var _ = f;
        var (t2, _, _) = await f.Company("other");
        await b.SetAsync(cc, 2026, 1, 1000m);
        await Spend(f, t, cc, 1, 400m);
        await Spend(f, t, cc, 3, 300m);

        var mine = await b.ReportAsync(2026);
        Assert.Equal(400m, mine.Rows.Single(x => x.Month == 1).Actual);
        Assert.Null(mine.Rows.Single(x => x.Month == 3).Budget);
        Assert.Equal(300m, mine.Rows.Single(x => x.Month == 3).Actual);

        var other = await new BudgetService(f.Factory, t2).ReportAsync(2026);
        Assert.Empty(other.Rows);

        await b.SetAsync(cc, 2026, 1, 2000m);
        var edited = await b.ReportAsync(2026);
        Assert.Equal(2000m, edited.Rows.Single(x => x.Month == 1).Budget);
        Assert.Equal(1600m, edited.Rows.Single(x => x.Month == 1).Variance);
        Assert.Equal(2000m, edited.TotalBudget);
    }

    [Fact]
    public async Task T4_a_closed_month_keeps_the_actual_the_ledger_holds()
    {
        var (f, t, b, cc) = await Setup(); await using var _ = f;
        await b.SetAsync(cc, 2026, 1, 1000m);
        await Spend(f, t, cc, 1, 800m);
        await new LedgerService(f.Factory, t).ClosePeriodAsync(2026, 1);

        await b.SetAsync(cc, 2026, 1, 100m);
        var r = await b.ReportAsync(2026);
        var jan = r.Rows.Single(x => x.Month == 1);
        Assert.Equal(800m, jan.Actual);
        Assert.Equal(100m, jan.Budget);
        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => Spend(f, t, cc, 1, 10m));
        Assert.Contains("2026-01", ex.Message);
    }

    [Fact]
    public async Task T5_switching_blocking_on_stops_a_posting_that_passes_the_budget()
    {
        var (f, t, b, cc) = await Setup(); await using var _ = f;
        await b.SetAsync(cc, 2026, 1, 100m);
        await using (var db = f.Factory.Create(t))
        {
            db.TenantSettings.Add(new TenantSetting { TenantId = t, Key = BudgetService.BlockingKey, Value = "true" });
            await db.SaveChangesAsync();
        }
        Assert.True((await b.SettingsAsync()).Blocking);
        await Spend(f, t, cc, 1, 60m);
        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => Spend(f, t, cc, 1, 60m));
        Assert.Contains("budget", ex.Message);
        Assert.Equal(60m, (await b.ReportAsync(2026)).Rows.Single(x => x.Month == 1).Actual);

        // A posting with no cost centre is not a budget question and still goes through.
        await new LedgerService(f.Factory, t).PostAsync(new DateOnly(2026, 1, 20), "No centre",
            new[] { new PostingLine("5100", 500m, 0), new PostingLine("1000", 0, 500m) });
    }
}
