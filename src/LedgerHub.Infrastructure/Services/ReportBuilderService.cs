using System.Globalization;
using System.Text;
using LedgerHub.Domain.Common;
using LedgerHub.Domain.Reports;
using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Services;

/// <summary>LH-074: saved report filters, the files a run produces, and the schedule that runs them.</summary>
public class ReportBuilderService : TenantService
{
    public ReportBuilderService(TenantDbFactory f, Guid tenantId, Guid? userId = null) : base(f, tenantId, userId) { }

    public static readonly string[] ReportKeys = { "trial-balance" };
    public static readonly string[] Schedules = { "None", "Weekly", "Monthly" };

    public static TimeSpan Period(string schedule) => schedule switch
    {
        "Weekly" => TimeSpan.FromDays(7),
        "Monthly" => TimeSpan.FromDays(30),
        _ => TimeSpan.Zero
    };

    public async Task<SavedReport> SaveAsync(string name, string reportKey, DateOnly from, DateOnly to,
        Guid? costCentreId, string groupBy, string schedule, string? recipients, string createdBy = "user")
    {
        if (string.IsNullOrWhiteSpace(name)) throw new Domain.Master.DomainRuleException("A saved report needs a name.");
        if (!ReportKeys.Contains(reportKey)) throw new Domain.Master.DomainRuleException($"Unknown report '{reportKey}'.");
        if (!Schedules.Contains(schedule)) throw new Domain.Master.DomainRuleException($"Unknown schedule '{schedule}'.");
        if (to < from) throw new Domain.Master.DomainRuleException("The end of the period cannot be before its start.");

        await using var db = Db();
        var r = new SavedReport
        {
            TenantId = TenantId, Name = name.Trim(), ReportKey = reportKey, From = from, To = to,
            CostCentreId = costCentreId, GroupBy = string.IsNullOrWhiteSpace(groupBy) ? "account" : groupBy,
            Schedule = schedule, Recipients = string.IsNullOrWhiteSpace(recipients) ? null : recipients.Trim(),
            CreatedBy = createdBy,
            NextRunUtc = schedule == "None" ? null : DateTime.UtcNow + Period(schedule)
        };
        db.SavedReports.Add(r);
        await db.SaveChangesAsync();
        return r;
    }

    public async Task<IReadOnlyList<SavedReport>> ListAsync()
    {
        await using var db = Db();
        return await db.SavedReports.AsNoTracking().OrderBy(r => r.Name).ToListAsync();
    }

    public async Task<SavedReport> GetAsync(Guid id)
    {
        await using var db = Db();
        return await db.SavedReports.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id)
               ?? throw new Domain.Master.DomainRuleException("Saved report not found.");
    }

    public async Task<IReadOnlyList<SavedReportRun>> RunsAsync(Guid id, int take = 20)
    {
        await using var db = Db();
        return await db.SavedReportRuns.AsNoTracking().Where(r => r.SavedReportId == id)
            .OrderByDescending(r => r.RunUtc).Take(take).ToListAsync();
    }

    /// <summary>The rows the saved filter produces, straight from the report service.</summary>
    public async Task<IReadOnlyList<ReportRow>> RowsAsync(SavedReport r) =>
        await new ReportService(F, TenantId, UserId).TrialBalanceAsync(r.From, r.To, r.CostCentreId);

    public async Task<(byte[] bytes, string contentType, string fileName)> BuildAsync(SavedReport r, string format)
    {
        var rows = await RowsAsync(r);
        var stem = $"{r.ReportKey}-{r.From:yyyyMMdd}-{r.To:yyyyMMdd}";
        return format switch
        {
            "csv" => (Encoding.UTF8.GetBytes(Csv(r, rows)), "text/csv", stem + ".csv"),
            "xlsx" => (Encoding.UTF8.GetBytes(ExcelXml(r, rows)), "application/vnd.ms-excel", stem + ".xls"),
            "pdf" => (Pdf(r, rows), "application/pdf", stem + ".pdf"),
            _ => throw new Domain.Master.DomainRuleException($"Unknown export format '{format}'.")
        };
    }

    private static string Csv(SavedReport r, IReadOnlyList<ReportRow> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Code,Name,Debit,Credit,Balance");
        foreach (var row in rows)
            sb.AppendLine(string.Join(',', new[]
            {
                Quote(row.Code), Quote(row.Name),
                row.Debit.ToString("0.00", CultureInfo.InvariantCulture),
                row.Credit.ToString("0.00", CultureInfo.InvariantCulture),
                row.Balance.ToString("0.00", CultureInfo.InvariantCulture)
            }));
        return sb.ToString();
    }

    private static string Quote(string v) => v.Contains(',') || v.Contains('"') ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;

    /// <summary>SpreadsheetML 2003: a workbook Excel opens without any package.</summary>
    private static string ExcelXml(SavedReport r, IReadOnlyList<ReportRow> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\"?>");
        sb.AppendLine("<?mso-application progid=\"Excel.Sheet\"?>");
        sb.AppendLine("<Workbook xmlns=\"urn:schemas-microsoft-com:office:spreadsheet\" xmlns:ss=\"urn:schemas-microsoft-com:office:spreadsheet\">");
        sb.AppendLine(" <Worksheet ss:Name=\"Report\"><Table>");
        sb.Append("  <Row>");
        foreach (var head in new[] { "Code", "Name", "Debit", "Credit", "Balance" })
            sb.Append($"<Cell><Data ss:Type=\"String\">{System.Security.SecurityElement.Escape(head)}</Data></Cell>");
        sb.AppendLine("</Row>");
        foreach (var row in rows)
        {
            sb.AppendLine("  <Row>" +
                $"<Cell><Data ss:Type=\"String\">{System.Security.SecurityElement.Escape(row.Code)}</Data></Cell>" +
                $"<Cell><Data ss:Type=\"String\">{System.Security.SecurityElement.Escape(row.Name)}</Data></Cell>" +
                $"<Cell><Data ss:Type=\"Number\">{row.Debit.ToString("0.00", CultureInfo.InvariantCulture)}</Data></Cell>" +
                $"<Cell><Data ss:Type=\"Number\">{row.Credit.ToString("0.00", CultureInfo.InvariantCulture)}</Data></Cell>" +
                $"<Cell><Data ss:Type=\"Number\">{row.Balance.ToString("0.00", CultureInfo.InvariantCulture)}</Data></Cell></Row>");
        }
        sb.AppendLine(" </Table></Worksheet></Workbook>");
        return sb.ToString();
    }

    /// <summary>A one-page PDF written by hand: the report title, the period and one line per row.</summary>
    private static byte[] Pdf(SavedReport r, IReadOnlyList<ReportRow> rows)
    {
        var lines = new List<string> { $"{r.Name} ({r.ReportKey})", $"{r.From:yyyy-MM-dd} to {r.To:yyyy-MM-dd}" };
        lines.AddRange(rows.Select(x => $"{x.Code} {x.Name}: debit {x.Debit:0.00} credit {x.Credit:0.00} balance {x.Balance:0.00}"));

        var content = new StringBuilder("BT /F1 10 Tf 40 800 Td 14 TL\n");
        foreach (var line in lines)
            content.Append('(').Append(line.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)")).Append(") Tj T*\n");
        content.Append("ET");
        var stream = content.ToString();

        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 5 0 R >> >> /Contents 4 0 R >>",
            $"<< /Length {Encoding.ASCII.GetByteCount(stream)} >>\nstream\n{stream}\nendstream",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"
        };

        var sb = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Count; i++)
        {
            offsets.Add(Encoding.ASCII.GetByteCount(sb.ToString()));
            sb.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = Encoding.ASCII.GetByteCount(sb.ToString());
        sb.Append($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var off in offsets) sb.Append($"{off:D10} 00000 n \n");
        sb.Append($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(sb.ToString());
    }

    /// <summary>Run one saved report now. Returns null when the schedule marker says it already ran in this period.</summary>
    public async Task<SavedReportRun?> RunAsync(Guid id, DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        await using var db = Db();
        var r = await db.SavedReports.FirstOrDefaultAsync(x => x.Id == id)
                ?? throw new Domain.Master.DomainRuleException("Saved report not found.");

        var period = Period(r.Schedule);
        if (period > TimeSpan.Zero && r.LastRunUtc is { } last && last + period > now) return null;

        var rows = await new ReportService(F, TenantId, UserId).TrialBalanceAsync(r.From, r.To, r.CostCentreId);
        var csv = Encoding.UTF8.GetBytes(Csv(r, rows));
        var run = new SavedReportRun
        {
            TenantId = TenantId, SavedReportId = r.Id, RunUtc = now, RowCount = rows.Count,
            FileName = $"{r.ReportKey}-{r.From:yyyyMMdd}-{r.To:yyyyMMdd}.csv", ContentType = "text/csv",
            FileBytes = csv,
            // Email needs a configured provider; without one the run still produces the file and says so.
            Delivery = string.IsNullOrWhiteSpace(r.Recipients) ? "Stored" : "NotSent"
        };
        db.SavedReportRuns.Add(run);
        r.LastRunUtc = now;
        if (period > TimeSpan.Zero && (r.NextRunUtc is null || r.NextRunUtc <= now)) r.NextRunUtc = now + period;
        await db.SaveChangesAsync();
        return run;
    }

    /// <summary>Queue a job for every saved report whose next run is due, and move the marker forward.</summary>
    public async Task<int> EnqueueDueAsync(DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        await using var db = Db();
        var due = await db.SavedReports
            .Where(r => r.Schedule != "None" && (r.NextRunUtc == null || r.NextRunUtc <= now))
            .ToListAsync();
        if (due.Count == 0) return 0;
        var queue = new JobQueue(F, TenantId, () => now, _ => { });
        foreach (var r in due)
        {
            await queue.EnqueueAsync("reports.scheduled", r.Id.ToString(), 3);
            r.NextRunUtc = now + Period(r.Schedule);
        }
        await db.SaveChangesAsync();
        return due.Count;
    }
}
