using LedgerHub.Domain.Audit;
using LedgerHub.Domain.Finance;
using LedgerHub.Domain.Identity;
using LedgerHub.Domain.Platform;
using LedgerHub.Domain.Tenancy;
using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Services;

public class QuotaExceededException : Exception
{
    public QuotaExceededException(string message) : base(message) { }
}

/// <summary>LH-013 company lifecycle, LH-014 plans and quotas. There is deliberately no delete.</summary>
public class PlatformService
{
    private readonly TenantDbFactory _f;
    public PlatformService(TenantDbFactory f) => _f = f;

    // Chart template and approval defaults are configurable data, not logic. Egypt-first starter set.
    public static readonly (string Code, string Ar, string En, string Type)[] ChartTemplate =
    {
        ("1000", "النقدية", "Cash", "Asset"),
        ("1100", "العملاء", "Accounts receivable", "Asset"),
        ("2000", "الموردون", "Accounts payable", "Liability"),
        ("2100", "رواتب مستحقة", "Payroll payable", "Liability"),
        ("3000", "حقوق الملكية", "Equity", "Equity"),
        ("4000", "الإيرادات", "Revenue", "Revenue"),
        ("5000", "مصروف الرواتب", "Salary expense", "Expense"),
    };

    /// <summary>Group (header) accounts. Posting accounts whose code starts with the group's digit sit under it.</summary>
    public static readonly (string Code, string Ar, string En, string Type)[] GroupTemplate =
    {
        ("1", "الأصول", "Assets", "Asset"),
        ("2", "الخصوم", "Liabilities", "Liability"),
        ("3", "حقوق الملكية", "Equity group", "Equity"),
        ("4", "الإيرادات", "Income group", "Revenue"),
        ("5", "المصروفات", "Expenses", "Expense"),
    };

    public static int ChartTemplateCount => GroupTemplate.Length + ChartTemplate.Length;

    public static readonly Dictionary<string, string> ApprovalDefaults = new()
    {
        ["approval.journal.steps"] = "1",
        ["approval.payment.steps"] = "2",
        ["approval.reminder.hours"] = "24",
        ["approval.escalation.hours"] = "48",
    };

    public async Task<Plan> AddPlanAsync(string code, string name, int min, int max)
    {
        await using var db = _f.Create(null, asAppRole: false);
        var p = new Plan { Code = code, Name = name, MinEmployees = min, MaxEmployees = max };
        db.Plans.Add(p);
        await db.SaveChangesAsync();
        return p;
    }

    public async Task<Tenant> CreateCompanyAsync(string name, string shortName, string adminEmail, string tempPassword,
        Guid? planId = null)
    {
        Tenant tenant;
        await using (var plat = _f.Create(null, asAppRole: false))
        {
            tenant = new Tenant { Name = name, ShortName = shortName.ToLowerInvariant(), PlanId = planId };
            plat.Tenants.Add(tenant);
            await plat.SaveChangesAsync();
        }

        await using var db = _f.Create(tenant.Id, asAppRole: false);
        var admin = new Role { TenantId = tenant.Id, Name = "Admin" };
        var accountant = new Role { TenantId = tenant.Id, Name = "Accountant" };
        var viewer = new Role { TenantId = tenant.Id, Name = "Viewer" };
        db.Roles.AddRange(admin, accountant, viewer);
        foreach (var p in Permissions.All)
            db.RolePermissions.Add(new RolePermission { TenantId = tenant.Id, RoleId = admin.Id, Permission = p });
        foreach (var p in new[] { Permissions.FinanceView, Permissions.FinancePost })
            db.RolePermissions.Add(new RolePermission { TenantId = tenant.Id, RoleId = accountant.Id, Permission = p });
        db.RolePermissions.Add(new RolePermission { TenantId = tenant.Id, RoleId = viewer.Id, Permission = Permissions.FinanceView });
        db.Users.Add(new AppUser
        {
            TenantId = tenant.Id, UserName = "admin", Email = adminEmail, RoleId = admin.Id,
            PasswordHash = PasswordHasher.Hash(tempPassword)
        });
        var groups = new Dictionary<char, Guid>();
        foreach (var g in GroupTemplate)
        {
            var acc = new Account { TenantId = tenant.Id, Code = g.Code, NameAr = g.Ar, NameEn = g.En, Type = g.Type, IsPosting = false };
            groups[g.Code[0]] = acc.Id;
            db.Accounts.Add(acc);
        }
        foreach (var a in ChartTemplate)
            db.Accounts.Add(new Account { TenantId = tenant.Id, Code = a.Code, NameAr = a.Ar, NameEn = a.En, Type = a.Type, ParentId = groups[a.Code[0]] });
        foreach (var kv in ApprovalDefaults)
            db.TenantSettings.Add(new TenantSetting { TenantId = tenant.Id, Key = kv.Key, Value = kv.Value });
        db.AuditEntries.Add(new AuditEntry { TenantId = tenant.Id, Action = "tenant.create", Entity = "Tenant", EntityId = tenant.Id.ToString() });
        await db.SaveChangesAsync();
        return tenant;
    }

    public async Task SuspendAsync(Guid tenantId, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new ArgumentException("A reason is required.", nameof(reason));
        await using var db = _f.Create(tenantId, asAppRole: false);
        var t = await db.Tenants.FirstAsync(x => x.Id == tenantId);
        t.Status = TenantStatus.Suspended;
        t.SuspensionReason = reason;
        db.AuditEntries.Add(new AuditEntry { TenantId = tenantId, Action = "tenant.suspend", Entity = "Tenant", EntityId = tenantId.ToString(), After = System.Text.Json.JsonSerializer.Serialize(new { reason }) });
        await db.SaveChangesAsync();
    }

    public async Task ChangePlanAsync(Guid tenantId, Guid planId)
    {
        await using var db = _f.Create(tenantId, asAppRole: false);
        var t = await db.Tenants.FirstAsync(x => x.Id == tenantId);
        t.PlanId = planId;
        db.AuditEntries.Add(new AuditEntry { TenantId = tenantId, Action = "tenant.plan.change", Entity = "Tenant", EntityId = tenantId.ToString(), After = System.Text.Json.JsonSerializer.Serialize(new { planId }) });
        await db.SaveChangesAsync();
    }

    /// <summary>Call before adding an employee. Throws QuotaExceededException when the plan band is full.</summary>
    public async Task EnsureCanAddEmployeeAsync(Guid tenantId, int currentEmployeeCount)
    {
        await using var db = _f.Create(null, asAppRole: false);
        var t = await db.Tenants.AsNoTracking().FirstAsync(x => x.Id == tenantId);
        if (t.PlanId == null) return; // no plan assigned: no band limit
        var plan = await db.Plans.AsNoTracking().FirstAsync(p => p.Id == t.PlanId);
        if (currentEmployeeCount >= plan.MaxEmployees)
            throw new QuotaExceededException(
                $"Your plan '{plan.Name}' allows up to {plan.MaxEmployees} employees. Upgrade the plan to add more.");
    }
}
