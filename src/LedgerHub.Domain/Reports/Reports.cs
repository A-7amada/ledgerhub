using LedgerHub.Domain.Common;

namespace LedgerHub.Domain.Reports;

/// <summary>LH-074: a report the company saved, with the filter it was saved with and the schedule it runs on.</summary>
public class SavedReport : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Which report: trial-balance or project-margin.</summary>
    public string ReportKey { get; set; } = "";
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
    public Guid? CostCentreId { get; set; }
    public string GroupBy { get; set; } = "account";
    /// <summary>None, Weekly or Monthly.</summary>
    public string Schedule { get; set; } = "None";
    /// <summary>Comma-separated email addresses, or null when the run only stores the file.</summary>
    public string? Recipients { get; set; }
    public DateTime? NextRunUtc { get; set; }
    public DateTime? LastRunUtc { get; set; }
    public string CreatedBy { get; set; } = "";
}

/// <summary>LH-074: one run of a saved report: what it produced and what happened to it.</summary>
public class SavedReportRun : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid SavedReportId { get; set; }
    public DateTime RunUtc { get; set; }
    public int RowCount { get; set; }
    public string FileName { get; set; } = "";
    /// <summary>Stored, Sent or NotSent: what the run did with the file.</summary>
    public string Delivery { get; set; } = "Stored";
    public string ContentType { get; set; } = "text/csv";
    public byte[]? FileBytes { get; set; }
}
