using LedgerHub.Domain.Common;

namespace LedgerHub.Domain.Finance;

/// <summary>LH-102: a journal template the job queue repeats on a monthly schedule.</summary>
public class RecurringJournal : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>Day of the month the entry is dated. Capped at the month's last day.</summary>
    public int DayOfMonth { get; set; } = 1;
    public DateOnly StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>First day of the last month generated; the queue continues from the next month.</summary>
    public DateOnly? LastGeneratedMonth { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

public class RecurringJournalLine : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid RecurringJournalId { get; set; }
    public string AccountCode { get; set; } = "";
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
    public Guid? CostCentreId { get; set; }
}
