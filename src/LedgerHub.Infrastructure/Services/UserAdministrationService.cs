using LedgerHub.Domain.Audit;
using System.Text.Json;
using LedgerHub.Domain.Identity;
using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Services;

public record RoleOption(Guid Id, string Name);

public record ManagedUser(Guid Id, string UserName, string Email, string Role, bool IsActive, DateTime? LockedUntil);

/// <summary>
/// LH-145: a company admin adds users, changes a role, deactivates a user and resets a password.
/// Until this existed a company could only ever have the one admin it was created with, so no second
/// approver was possible and segregation of duties could not be real.
/// </summary>
public class UserAdministrationService : TenantService
{
    public UserAdministrationService(TenantDbFactory f, Guid t, Guid? u = null) : base(f, t, u) { }

    public async Task<List<ManagedUser>> ListAsync()
    {
        await using var db = Db();
        var roles = await db.Roles.AsNoTracking().ToDictionaryAsync(r => r.Id, r => r.Name);
        var users = await db.Users.AsNoTracking().OrderBy(u => u.UserName).ToListAsync();
        return users.Select(u => new ManagedUser(u.Id, u.UserName, u.Email,
            u.RoleId is { } id && roles.TryGetValue(id, out var n) ? n : "", u.IsActive, u.LockoutEndUtc)).ToList();
    }

    public async Task<List<RoleOption>> RolesAsync()
    {
        await using var db = Db();
        return await db.Roles.AsNoTracking().OrderBy(r => r.Name).Select(r => new RoleOption(r.Id, r.Name)).ToListAsync();
    }

    private static void CheckPassword(string password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < 8)
            throw new DomainRuleException("The password must be at least 8 characters.");
    }

    public async Task<AppUser> AddAsync(string userName, string email, Guid roleId, string password)
    {
        userName = (userName ?? "").Trim();
        if (userName.Length < 3) throw new DomainRuleException("The user name must be at least 3 characters.");
        CheckPassword(password);
        await using var db = Db();
        if (await db.Users.AnyAsync(u => u.UserName == userName))
            throw new DomainRuleException($"User '{userName}' already exists.");
        if (!await db.Roles.AnyAsync(r => r.Id == roleId))
            throw new DomainRuleException("That role is not one of this company's roles.");
        var u = new AppUser { TenantId = TenantId, UserName = userName, Email = (email ?? "").Trim(), RoleId = roleId, PasswordHash = PasswordHasher.Hash(password), IsActive = true };
        db.Users.Add(u);
        db.AuditEntries.Add(new AuditEntry { TenantId = TenantId, Action = "user.add", Entity = "AppUser", EntityId = u.Id.ToString(),
            After = JsonSerializer.Serialize(new { userName = u.UserName, email = u.Email, roleId }) });
        await db.SaveChangesAsync();
        return u;
    }

    private async Task<AppUser> Load(AppDbContext db, Guid userId) =>
        await db.Users.FirstOrDefaultAsync(u => u.Id == userId) ?? throw new DomainRuleException("That user is not in the list.");

    /// <summary>Refuses to leave the company without an active admin.</summary>
    private async Task GuardLastAdminAsync(AppDbContext db, AppUser user, Guid? newRoleId, bool deactivating)
    {
        var adminRoleId = await db.Roles.Where(r => r.Name == "Admin").Select(r => (Guid?)r.Id).FirstOrDefaultAsync();
        if (adminRoleId == null || !user.IsActive || user.RoleId != adminRoleId) return;
        var losesAdmin = deactivating || newRoleId != adminRoleId;
        if (!losesAdmin) return;
        var others = await db.Users.CountAsync(u => u.Id != user.Id && u.IsActive && u.RoleId == adminRoleId);
        if (others == 0) throw new DomainRuleException("This is the last active admin. Give another user the admin role first.");
    }

    public async Task SetRoleAsync(Guid userId, Guid roleId)
    {
        await using var db = Db();
        var u = await Load(db, userId);
        if (!await db.Roles.AnyAsync(r => r.Id == roleId)) throw new DomainRuleException("That role is not one of this company's roles.");
        await GuardLastAdminAsync(db, u, roleId, deactivating: false);
        var before = u.RoleId;
        u.RoleId = roleId;
        db.AuditEntries.Add(new AuditEntry { TenantId = TenantId, Action = "user.role", Entity = "AppUser", EntityId = u.Id.ToString(),
            After = JsonSerializer.Serialize(new { before, after = roleId }) });
        await db.SaveChangesAsync();
    }

    public async Task SetActiveAsync(Guid userId, bool active)
    {
        await using var db = Db();
        var u = await Load(db, userId);
        if (active == u.IsActive) return;
        if (!active) await GuardLastAdminAsync(db, u, null, deactivating: true);
        u.IsActive = active;
        db.AuditEntries.Add(new AuditEntry { TenantId = TenantId, Action = active ? "user.activate" : "user.deactivate", Entity = "AppUser", EntityId = u.Id.ToString() });
        await db.SaveChangesAsync();
    }

    public async Task ResetPasswordAsync(Guid userId, string password)
    {
        CheckPassword(password);
        await using var db = Db();
        var u = await Load(db, userId);
        u.PasswordHash = PasswordHasher.Hash(password);
        u.FailedAccessCount = 0;
        u.LockoutEndUtc = null;
        db.AuditEntries.Add(new AuditEntry { TenantId = TenantId, Action = "user.reset", Entity = "AppUser", EntityId = u.Id.ToString() });
        await db.SaveChangesAsync();
    }
}
