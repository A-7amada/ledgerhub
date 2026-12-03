using LedgerHub.Domain.Common;

namespace LedgerHub.Domain.Identity;

public class AppUser : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string UserName { get; set; } = "";
    public string Email { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public Guid? RoleId { get; set; }
    public bool IsActive { get; set; } = true;
    public int FailedAccessCount { get; set; }
    public DateTime? LockoutEndUtc { get; set; }
    public bool TotpEnabled { get; set; }
    public string? TotpSecret { get; set; }
}

public class Role : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Name { get; set; } = "";
    public bool RequireTotp { get; set; }
}

public class RolePermission : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid RoleId { get; set; }
    /// <summary>Permission key such as "finance.view" or "users.manage".</summary>
    public string Permission { get; set; } = "";
}

public static class Permissions
{
    public const string UsersManage = "users.manage";
    public const string FinanceView = "finance.view";
    public const string FinancePost = "finance.post";
    public const string AuditView = "audit.view";
    public const string SettingsManage = "settings.manage";
    public const string PeriodsReopen = "periods.reopen";
    public static readonly string[] All = { UsersManage, FinanceView, FinancePost, AuditView, SettingsManage, PeriodsReopen };
}
