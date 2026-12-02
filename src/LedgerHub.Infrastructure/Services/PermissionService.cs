using LedgerHub.Domain.Audit;
using LedgerHub.Domain.Identity;
using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Services;

/// <summary>LH-012: role-to-permission check. A denial is audited.</summary>
public class PermissionService
{
    private readonly TenantDbFactory _f;
    public PermissionService(TenantDbFactory f) => _f = f;

    public async Task<bool> CheckAsync(Guid tenantId, Guid userId, string permission)
    {
        await using var db = _f.Create(tenantId, userId);
        var allowed = await (from u in db.Users
                             where u.Id == userId && u.IsActive
                             join rp in db.RolePermissions on u.RoleId equals (Guid?)rp.RoleId
                             where rp.Permission == permission
                             select rp.Id).AnyAsync();
        if (!allowed)
        {
            db.AuditEntries.Add(new AuditEntry
            {
                TenantId = tenantId, UserId = userId, Action = "permission.denied",
                Entity = "Permission", EntityId = permission
            });
            await db.SaveChangesAsync();
        }
        return allowed;
    }
}
