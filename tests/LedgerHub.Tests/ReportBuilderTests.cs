using System.Text;
using LedgerHub.Domain.Finance;
using LedgerHub.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-074
public class ReportBuilderTests
{
    private static async Task<(S2Fixture f, Guid t, Guid cc)> Setup()
    {
        var f = new S2Fixture(); var (t, _, _) = await f.Company();
        var cc = (await new OrganizationService(f.Factory, t).AddCostCentreAsync("CC1", "مركز", "Centre one")).Id;
        await new LedgerService(f.Factory, t).PostAsync(new DateOnly(2026, 2, 10), "Rent",
            new[] { new PostingLine("5100", 600m, 0, cc), new PostingLine("1000", 0, 600m) });
        return (f, t, cc);
    }

    [Fact]
    public async Task T1_a_due_saved_report_queues_one_job_and_runs_once_per_period()
    {
        var (f, t, cc) = await Setup(); await using var _ = f;
        var svc = new ReportBuilderService(f.Factory, t);
        var saved = await svc.SaveAsync("Monthly rent", "trial-balance", new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28), cc, "account", "Weekly", null);

        var now = DateTime.UtcNow.AddDays(8);   // the first run is a week after the save, so this is when it comes due
        Assert.Equal(1, await svc.EnqueueDueAsync(now));
        await using (var db = f.Factory.Create(t))
        {
            var jobs = await db.Jobs.Where(j => j.Type == "reports.scheduled").ToListAsync();
            Assert.Single(jobs);
            Assert.Equal(saved.Id.ToString(), jobs[0].Payload);
        }
        Assert.Equal(0, await svc.EnqueueDueAsync(now));   // the marker moved forward, so nothing is due

        var expectedRows = (await svc.RowsAsync(saved)).Count;
        var run = await svc.RunAsync(saved.Id, now);
        Assert.NotNull(run);
        Assert.Equal(expectedRows, run!.RowCount);
        Assert.Equal("trial-balance-20260201-20260228.csv", run.FileName);
        Assert.NotNull(run.FileBytes);

        // A second run inside the same week is skipped by the marker.
        Assert.Null(await svc.RunAsync(saved.Id, now.AddMinutes(30)));
        Assert.Single(await svc.RunsAsync(saved.Id));
    }

    [Fact]
    public async Task T2_a_saved_filter_round_trips_and_matches_a_direct_run()
    {
        var (f, t, cc) = await Setup(); await using var _ = f;
        var svc = new ReportBuilderService(f.Factory, t);
        var saved = await svc.SaveAsync("Feb rent", "trial-balance", new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28), cc, "cost-centre", "None", "ops@example.com");

        var list = await svc.ListAsync();
        var one = Assert.Single(list);
        Assert.Equal("Feb rent", one.Name);
        Assert.Equal("cost-centre", one.GroupBy);
        Assert.Equal(cc, one.CostCentreId);
        Assert.Null(one.NextRunUtc);   // a manual report has no schedule

        var again = await svc.GetAsync(saved.Id);
        Assert.Equal(one.From, again.From);
        Assert.Equal(one.To, again.To);

        var mine = await svc.RowsAsync(again);
        var direct = await new ReportService(f.Factory, t).TrialBalanceAsync(again.From, again.To, again.CostCentreId);
        Assert.Equal(direct.Count, mine.Count);
        Assert.Equal(direct.Select(r => r.Code), mine.Select(r => r.Code));
        Assert.Equal(direct.Sum(r => r.Balance), mine.Sum(r => r.Balance));
    }


    [Fact]
    public async Task T4_email_needs_a_provider_and_the_run_says_what_it_did()
    {
        var (f, t, cc) = await Setup(); await using var _ = f;
        var svc = new ReportBuilderService(f.Factory, t);
        var withRecipients = await svc.SaveAsync("To ops", "trial-balance", new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28), cc, "account", "None", "ops@example.com");
        var without = await svc.SaveAsync("Store only", "trial-balance", new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28), cc, "account", "None", null);

        var sent = await svc.RunAsync(withRecipients.Id);
        var stored = await svc.RunAsync(without.Id);
        Assert.NotNull(sent);
        Assert.NotNull(stored);
        // No email provider is configured on this deployment, so the run records NotSent instead of failing the job.
        Assert.Equal("NotSent", sent!.Delivery);
        Assert.Equal("Stored", stored!.Delivery);
        Assert.NotNull(sent.FileBytes);
        Assert.Single(await svc.RunsAsync(withRecipients.Id));
    }

    [Fact]
    public async Task T3_the_exports_carry_the_same_rows()
    {
        var (f, t, cc) = await Setup(); await using var _ = f;
        var svc = new ReportBuilderService(f.Factory, t);
        var saved = await svc.SaveAsync("Feb rent", "trial-balance", new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28), cc, "account", "None", null);
        var rows = await svc.RowsAsync(saved);

        var (csvBytes, csvType, csvName) = await svc.BuildAsync(saved, "csv");
        var csv = Encoding.UTF8.GetString(csvBytes);
        Assert.Equal("text/csv", csvType);
        Assert.Equal("trial-balance-20260201-20260228.csv", csvName);
        Assert.StartsWith("Code,Name,Debit,Credit,Balance", csv);
        Assert.Equal(rows.Count + 1, csv.TrimEnd().Split('\n').Length);

        var (xlsBytes, xlsType, xlsName) = await svc.BuildAsync(saved, "xlsx");
        var xls = Encoding.UTF8.GetString(xlsBytes);
        Assert.Contains("Excel.Sheet", xlsType + xls);
        Assert.EndsWith(".xls", xlsName);
        Assert.Contains("<Workbook", xls);
        Assert.Equal(rows.Count + 1, xls.Split("<Row>").Length - 1);   // the header row plus one per report row

        var (pdfBytes, pdfType, pdfName) = await svc.BuildAsync(saved, "pdf");
        var pdf = Encoding.ASCII.GetString(pdfBytes);
        Assert.Equal("application/pdf", pdfType);
        Assert.EndsWith(".pdf", pdfName);
        Assert.StartsWith("%PDF-1.4", pdf);
        Assert.Contains("Feb rent", pdf);
        Assert.Contains("%%EOF", pdf);
        Assert.Equal(rows.Count + 2, pdf.Split(" Tj").Length - 1);     // title, period line, one per row
    }
}
