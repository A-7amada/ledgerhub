using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-102
public class RecurringTests
{
    private static readonly DateOnly Start = new(2026, 1, 1);
    private static readonly DateOnly YearEnd = new(2026, 12, 31);

    private static async Task<(S2Fixture f, Guid t, RecurringJournalService svc)> Setup()
    {
        var f = new S2Fixture(); var (t, _, _) = await f.Company();
        return (f, t, new RecurringJournalService(f.Factory, t));
    }

    private static Task<LedgerHub.Domain.Finance.RecurringJournal> AddMonthly(RecurringJournalService svc, string code = "RJ1") =>
        svc.AddAsync(code, "Rent", 10, Start, null, new[]
        {
            new RecurringLineInput("5100", 500m, 0), new RecurringLineInput("1000", 0, 500m)
        });

    private static async Task<List<LedgerHub.Domain.Ledger.Journal>> JournalsAsync(S2Fixture f, Guid t)
    {
        await using var db = f.Factory.Create(t);
        return await db.Journals.AsNoTracking().OrderBy(j => j.Date).ToListAsync();
    }

    [Fact]
    public async Task T1_a_monthly_template_generates_one_entry_a_month()
    {
        var (f, t, svc) = await Setup(); await using var _ = f;
        await AddMonthly(svc);
        var run = await svc.GenerateDueAsync(YearEnd);
        Assert.Equal(12, run.Generated);
        Assert.Equal(0, run.Skipped);

        var journals = await JournalsAsync(f, t);
        Assert.Equal(12, journals.Count);
        Assert.All(journals, j => Assert.Equal(10, j.Date.Day));
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 }, journals.Select(j => j.Date.Month).ToArray());
        Assert.All(journals, j => Assert.Equal("recurring_journal", j.SourceType));

        var again = await svc.GenerateDueAsync(YearEnd);
        Assert.Equal(0, again.Generated);
        Assert.Equal(12, (await JournalsAsync(f, t)).Count);
    }

    [Fact]
    public async Task T2_a_closed_period_stops_the_template_and_alerts()
    {
        var (f, t, svc) = await Setup(); await using var _ = f;
        await AddMonthly(svc);
        await new LedgerService(f.Factory, t).ClosePeriodAsync(2026, 3);

        var run = await svc.GenerateDueAsync(YearEnd);
        Assert.Equal(2, run.Generated);
        Assert.Equal(1, run.Skipped);
        Assert.Equal("2026-03", run.SkippedPeriod);
        Assert.Equal(2, (await JournalsAsync(f, t)).Count);
        var template = (await svc.ListAsync()).Single().Template;
        Assert.True(template.IsActive);
        Assert.Equal(new DateOnly(2026, 2, 1), template.LastGeneratedMonth);

        await using (var db = f.Factory.Create(t))
        {
            Assert.True(await db.Notifications.AnyAsync(n => n.TemplateCode == "recurring.skipped" && n.BodyEn!.Contains("2026-03")));
            var p = await db.FiscalPeriods.FirstAsync(x => x.Year == 2026 && x.Month == 3);
            p.IsClosed = false;
            await db.SaveChangesAsync();
        }
        var rerun = await svc.GenerateDueAsync(YearEnd);
        Assert.Equal(10, rerun.Generated);
        Assert.Equal(12, (await JournalsAsync(f, t)).Count);
    }

    [Fact]
    public async Task T3_each_run_is_audited_and_traceable_to_the_template()
    {
        var (f, t, svc) = await Setup(); await using var _ = f;
        var template = await AddMonthly(svc);
        await svc.GenerateDueAsync(YearEnd);

        var journals = await JournalsAsync(f, t);
        Assert.All(journals, j => Assert.Equal(template.Id, j.SourceId));
        await using var db = f.Factory.Create(t);
        Assert.Equal(12, await db.AuditEntries.CountAsync(a => a.Action == "recurring.generated" && a.EntityId == template.Id.ToString()));
        Assert.Equal(1, await db.AuditEntries.CountAsync(a => a.Action == "recurring.created"));
        Assert.Equal(new DateOnly(2026, 12, 1), (await svc.ListAsync()).Single().Template.LastGeneratedMonth);
    }

    [Fact]
    public async Task T4_templates_are_validated_per_company_and_can_be_deactivated()
    {
        var (f, t, svc) = await Setup(); await using var _ = f;
        await Assert.ThrowsAsync<DomainRuleException>(() => svc.AddAsync("BAD", "One line", 5, Start, null,
            new[] { new RecurringLineInput("5100", 100m, 0) }));
        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => svc.AddAsync("BAD2", "Unbalanced", 5, Start, null,
            new[] { new RecurringLineInput("5100", 100m, 0), new RecurringLineInput("1000", 0, 90m) }));
        Assert.Contains("does not balance", ex.Message);

        var template = await AddMonthly(svc);
        await svc.DeactivateAsync(template.Id);
        Assert.Equal(0, (await svc.GenerateDueAsync(YearEnd)).Generated);
        Assert.Empty(await JournalsAsync(f, t));

        var (t2, _, _) = await f.Company("other");
        var other = new RecurringJournalService(f.Factory, t2);
        Assert.Empty(await other.ListAsync());
        Assert.Equal(0, (await other.GenerateDueAsync(YearEnd)).Generated);
    }
}
