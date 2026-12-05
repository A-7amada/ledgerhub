using LedgerHub.Domain.Common;

namespace LedgerHub.Domain.Workforce;

public class Employee : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Code { get; set; } = "";
    public string NameAr { get; set; } = "";
    public string NameEn { get; set; } = "";
    /// <summary>AES-GCM encrypted at rest.</summary>
    public string? NationalIdEnc { get; set; }
    public string? IbanEnc { get; set; }
    public DateOnly HireDate { get; set; }
    public DateOnly? TerminationDate { get; set; }
    public decimal BasicSalary { get; set; }
    /// <summary>Set when the record came from PeopleHub. Such records are read-only here.</summary>
    public string? ExternalId { get; set; }
    public bool ReadOnly { get; set; }
    /// <summary>LH-070: the sign-in this worker uses on the self-service portal. Null until it is linked.</summary>
    public Guid? UserId { get; set; }
}

public class EmployeeAssignment : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid CostCentreId { get; set; }
    public DateOnly FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
}

/// <summary>LH-097: the share of a worker's cost that belongs to a project, dated like the cost-centre assignment.</summary>
public class ProjectAssignment : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid ProjectId { get; set; }
    public DateOnly FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
    /// <summary>Share of the worker's pay that lands on this project, 0 to 100. Shares below 100 leave the rest unassigned.</summary>
    public decimal SharePct { get; set; } = 100m;
}

public class EmployeeAllowance : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid EmployeeId { get; set; }
    public string Name { get; set; } = "";
    public decimal Amount { get; set; }
}

public class Shift : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Name { get; set; } = "";
    public TimeOnly Start { get; set; }
    public TimeOnly End { get; set; }
    public int GraceMinutes { get; set; } = 10;
}

public class Punch : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid EmployeeId { get; set; }
    public DateTime AtUtc { get; set; }
    public string Source { get; set; } = "device"; // device or manual
    public string? DeviceId { get; set; }
}

public class ManualAttendance : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid EmployeeId { get; set; }
    public DateOnly Date { get; set; }
    public TimeOnly In { get; set; }
    public TimeOnly Out { get; set; }
    public string Reason { get; set; } = "";
    public Guid EnteredBy { get; set; }
    public string Status { get; set; } = "Pending"; // Pending, Approved
}

public class LeaveType : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public decimal AnnualDays { get; set; }
    public decimal CarryOverMax { get; set; }
}

public class LeaveLedgerEntry : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid LeaveTypeId { get; set; }
    public int Year { get; set; }
    public decimal Days { get; set; }
    public string Kind { get; set; } = ""; // Accrual, Use, Adjustment, CarryOver, Expire
    public string? Note { get; set; }
}

public class LeaveRequest : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid LeaveTypeId { get; set; }
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
    public decimal Days { get; set; }
    public string Status { get; set; } = "Pending"; // Pending, Approved, Rejected
    public Guid? ApprovalRequestId { get; set; }
}

public class PayrollRun : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public string Status { get; set; } = "Draft"; // Draft, Approved
    public Guid PreparedBy { get; set; }
    public Guid? ApprovedBy { get; set; }
    /// <summary>Settings used for this run (experimental, not legally certified). Frozen at creation.</summary>
    public string SettingsSnapshot { get; set; } = "{}";
    public Guid? JournalId { get; set; }
}

public class PayrollLine : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid RunId { get; set; }
    public Guid EmployeeId { get; set; }
    public Guid? CostCentreId { get; set; }
    public decimal Basic { get; set; }
    public decimal Allowances { get; set; }
    public decimal Overtime { get; set; }
    public decimal Gross { get; set; }
    public decimal Insurance { get; set; }
    public decimal EmployerInsurance { get; set; }
    public decimal Tax { get; set; }
    public decimal LoanDeduction { get; set; }
    public decimal Net { get; set; }
}

public class Loan : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid EmployeeId { get; set; }
    public decimal Principal { get; set; }
    public bool Settled { get; set; }
}

public class LoanInstalment : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid LoanId { get; set; }
    public int Seq { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public decimal Amount { get; set; }
    public string Status { get; set; } = "Due"; // Due, Paid, Settled
}
