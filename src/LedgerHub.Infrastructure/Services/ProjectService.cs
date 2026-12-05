using LedgerHub.Domain.Master;
using LedgerHub.Domain.Tenancy;
using LedgerHub.Domain.Workforce;
using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Services;

/// <summary>LH-096: project (job order) master data. Used projects are closed, never deleted.</summary>
public class ProjectService
{
    private readonly TenantDbFactory _f; private readonly Guid _t; private readonly Guid? _u;
    public ProjectService(TenantDbFactory f, Guid tenantId, Guid? userId = null) { _f = f; _t = tenantId; _u = userId; }

    public async Task<List<Project>> ListAsync()
    {
        await using var db = _f.Create(_t, _u);
        return await db.Projects.AsNoTracking().OrderBy(p => p.Code).ToListAsync();
    }

    public async Task<Project> AddAsync(string code, string name, Guid? customerId = null, Guid? costCentreId = null,
        DateOnly? startDate = null, DateOnly? endDate = null)
    {
        code = (code ?? "").Trim(); name = (name ?? "").Trim();
        if (code.Length == 0) throw new DomainRuleException("A project code is required.");
        if (name.Length == 0) throw new DomainRuleException("A project name is required.");
        if (startDate.HasValue && endDate.HasValue && endDate < startDate)
            throw new DomainRuleException("The end date is before the start date.");
        await using var db = _f.Create(_t, _u);
        if (await db.Projects.AnyAsync(p => p.Code == code))
            throw new DomainRuleException($"Project code {code} is already used in this company.");
        var p = new Project
        {
            TenantId = _t, Code = code, Name = name, CustomerId = customerId, CostCentreId = costCentreId,
            StartDate = startDate, EndDate = endDate, Status = "Open"
        };
        db.Projects.Add(p);
        await db.SaveChangesAsync();
        return p;
    }

    public async Task CloseAsync(Guid id)
    {
        await using var db = _f.Create(_t, _u);
        var p = await db.Projects.FirstOrDefaultAsync(x => x.Id == id) ?? throw new DomainRuleException("Project not found.");
        p.Status = "Closed";
        await db.SaveChangesAsync();
    }

    public async Task ReopenAsync(Guid id)
    {
        await using var db = _f.Create(_t, _u);
        var p = await db.Projects.FirstOrDefaultAsync(x => x.Id == id) ?? throw new DomainRuleException("Project not found.");
        p.Status = "Open";
        await db.SaveChangesAsync();
    }

    /// <summary>A project with any document behind it can only be closed; deleting it would orphan the cost.</summary>
    public async Task DeleteAsync(Guid id)
    {
        await using var db = _f.Create(_t, _u);
        var p = await db.Projects.FirstOrDefaultAsync(x => x.Id == id) ?? throw new DomainRuleException("Project not found.");
        if (p.IsUsed) throw new DomainRuleException($"Project {p.Code} has documents against it. Close it instead of deleting it.");
        db.Projects.Remove(p);
        await db.SaveChangesAsync();
    }

    public async Task<List<ProjectAssignment>> AssignmentsAsync()
    {
        await using var db = _f.Create(_t, _u);
        return await db.ProjectAssignments.AsNoTracking().OrderBy(a => a.EmployeeId).ThenBy(a => a.FromDate).ToListAsync();
    }

    /// <summary>LH-097: a dated share of a worker's pay that belongs to this project.</summary>
    public async Task AssignAsync(Guid projectId, Guid employeeId, DateOnly fromDate, DateOnly? toDate, decimal sharePct)
    {
        if (sharePct <= 0 || sharePct > 100) throw new DomainRuleException("The share must be more than 0 and at most 100 percent.");
        if (toDate.HasValue && toDate < fromDate) throw new DomainRuleException("The end date is before the start date.");
        await using var db = _f.Create(_t, _u);
        var project = await db.Projects.FirstOrDefaultAsync(x => x.Id == projectId) ?? throw new DomainRuleException("Project not found.");
        if (!await db.Employees.AnyAsync(e => e.Id == employeeId)) throw new DomainRuleException("Employee not found.");
        var existing = await db.ProjectAssignments.FirstOrDefaultAsync(a => a.EmployeeId == employeeId && a.ProjectId == projectId && a.FromDate == fromDate);
        if (existing != null) { existing.SharePct = sharePct; existing.ToDate = toDate; }
        else db.ProjectAssignments.Add(new ProjectAssignment { TenantId = _t, ProjectId = projectId, EmployeeId = employeeId, FromDate = fromDate, ToDate = toDate, SharePct = sharePct });
        project.IsUsed = true; // the project now has cost against it
        await db.SaveChangesAsync();
    }

    public async Task RemoveAssignmentAsync(Guid id)
    {
        await using var db = _f.Create(_t, _u);
        var a = await db.ProjectAssignments.FirstOrDefaultAsync(x => x.Id == id) ?? throw new DomainRuleException("Assignment not found.");
        db.ProjectAssignments.Remove(a);
        await db.SaveChangesAsync();
    }

    /// <summary>Called when a document or a payroll allocation first points at the project.</summary>
    public async Task MarkUsedAsync(Guid id)
    {
        await using var db = _f.Create(_t, _u);
        var p = await db.Projects.FirstOrDefaultAsync(x => x.Id == id) ?? throw new DomainRuleException("Project not found.");
        if (p.IsUsed) return;
        p.IsUsed = true;
        await db.SaveChangesAsync();
    }
}
