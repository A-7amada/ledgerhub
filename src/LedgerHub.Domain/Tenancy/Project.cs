using LedgerHub.Domain.Common;

namespace LedgerHub.Domain.Tenancy;

/// <summary>LH-096: a project (job order). Labour and stock are collected against it for the project margin.</summary>
public class Project : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public Guid? CustomerId { get; set; }
    public Guid? CostCentreId { get; set; }
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    /// <summary>Open or Closed. A closed project keeps its history and takes no new cost.</summary>
    public string Status { get; set; } = "Open";
    /// <summary>Set once a document or a payroll allocation points at the project. Used projects are closed, never deleted.</summary>
    public bool IsUsed { get; set; }
}
