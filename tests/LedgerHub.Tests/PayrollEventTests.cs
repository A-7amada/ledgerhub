using System.Text.Json;
using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-137 payroll.posted
public class PayrollEventTests
{
    private static string Event(string run, int version, decimal basic = 8000m, string period = "2026-12", string extra = "")
    {
        var emp = 1500m; var ee = 880m; var tax = 200m; var net = basic + emp - emp - ee - tax;
        return $@"{{""runId"":""{run}"",""period"":""{period}"",""calcVersion"":{version},""currency"":""EGP"",""newFutureField"":1{extra},""lines"":[
{{""component"":""basic"",""amount"":{basic}}},{{""component"":""employerInsurance"",""amount"":{emp}}},{{""component"":""employerInsuranceDue"",""amount"":{emp}}},
{{""component"":""employeeInsurance"",""amount"":{ee}}},{{""component"":""tax"",""amount"":{tax}}},{{""component"":""netPayable"",""amount"":{net}}}]}}";
    }
    private static async Task Post(S2Fixture f, Guid t, string json) { using var d = JsonDocument.Parse(json); await new PayrollEventPoster(f.Factory, t).PostAsync(d.RootElement.Clone()); }
    private static async Task<decimal> Balance(S2Fixture f, Guid t, string code)
    {
        await using var db = f.Factory.Create(t);
        var a = await db.Accounts.FirstAsync(x => x.Code == code);
        return await db.JournalLines.Where(l => l.AccountId == a.Id).SumAsync(l => l.Debit - l.Credit);
    }

    [Fact]
    public async Task T1_golden_event_posts_one_balanced_journal_that_ties_to_the_ledger_and_ignores_unknown_fields()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        await Post(f, t, Event("run-1", 1));
        Assert.Equal(9500m, await Balance(f, t, "5000"));
        Assert.Equal(-6920m, await Balance(f, t, "2100"));
        Assert.Equal(-2380m, await Balance(f, t, "2110"));
        Assert.Equal(-200m, await Balance(f, t, "2120"));
        await using var db = f.Factory.Create(t);
        Assert.Equal(1, await db.Journals.CountAsync(j => j.SourceType == "peoplehub_payroll"));
    }

    [Fact]
    public async Task T2_replay_creates_no_duplicate()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        await Post(f, t, Event("run-1", 1)); await Post(f, t, Event("run-1", 1));
        await using var db = f.Factory.Create(t);
        Assert.Equal(1, await db.Journals.CountAsync(j => j.SourceType == "peoplehub_payroll"));
        Assert.Equal(1, await db.PayrollPostings.CountAsync());
    }

    [Fact]
    public async Task T3_correction_reverses_and_reposts_never_overwrites()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        await Post(f, t, Event("run-1", 1)); await Post(f, t, Event("run-1", 2, basic: 9000m));
        await using var db = f.Factory.Create(t);
        Assert.Equal(3, await db.Journals.CountAsync(j => j.SourceType == "peoplehub_payroll")); // original, reversal, new
        Assert.Equal(10500m, await Balance(f, t, "5000"));
        Assert.Equal(1, await db.PayrollPostings.CountAsync(x => x.Superseded));
    }

    [Fact]
    public async Task T6_closed_period_refusal_names_the_period()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        await new LedgerService(f.Factory, t).ClosePeriodAsync(2026, 12);
        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => Post(f, t, Event("run-1", 1)));
        Assert.Contains("2026-12", ex.Message);
    }

    [Fact]
    public async Task Unknown_component_is_named_and_unbalanced_event_is_refused()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => Post(f, t, @"{""runId"":""r"",""period"":""2026-12"",""calcVersion"":1,""currency"":""EGP"",""lines"":[{""component"":""bonusX"",""amount"":5}]}"));
        Assert.Contains("bonusX", ex.Message);
        var ex2 = await Assert.ThrowsAsync<DomainRuleException>(() => Post(f, t, @"{""runId"":""r"",""period"":""2026-12"",""calcVersion"":1,""currency"":""EGP"",""lines"":[{""component"":""basic"",""amount"":5},{""component"":""netPayable"",""amount"":4}]}"));
        Assert.Contains("does not balance", ex2.Message);
    }
}
