using LedgerHub.Domain.Tenancy;
using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Services;

/// <summary>Configurable defaults (no hard-coded policy). Bind from configuration later.</summary>
public class AuthOptions
{
    public int LockoutThreshold { get; set; } = 5;
    public TimeSpan LockoutDuration { get; set; } = TimeSpan.FromMinutes(15);
}

public enum LoginStatus { Success, InvalidCredentials, LockedOut, TotpRequired, InvalidTotp, TenantSuspended }

public record LoginResult(LoginStatus Status, Guid? TenantId = null, Guid? UserId = null, string? Email = null);

public class AuthService
{
    private readonly TenantDbFactory _f;
    private readonly AuthOptions _o;
    private readonly Func<DateTime> _now;

    public AuthService(TenantDbFactory f, AuthOptions o, Func<DateTime>? now = null)
    { _f = f; _o = o; _now = now ?? (() => DateTime.UtcNow); }

    public async Task<LoginResult> LoginAsync(string tenantShortName, string userName, string password, string? totpCode)
    {
        Tenant? tenant;
        await using (var plat = _f.Create(null, asAppRole: false))
            tenant = await plat.Tenants.AsNoTracking().FirstOrDefaultAsync(t => t.ShortName == tenantShortName);
        if (tenant == null) return new LoginResult(LoginStatus.InvalidCredentials);
        // LH-081: a trial and a past-due company still sign in; suspended and archived do not.
        if (tenant.Status is TenantStatus.Suspended or TenantStatus.Archived)
            return new LoginResult(LoginStatus.TenantSuspended, tenant.Id);

        await using var db = _f.Create(tenant.Id);
        var user = await db.Users.FirstOrDefaultAsync(u => u.UserName == userName && u.IsActive);
        if (user == null) return new LoginResult(LoginStatus.InvalidCredentials);
        var now = _now();
        if (user.LockoutEndUtc > now) return new LoginResult(LoginStatus.LockedOut, tenant.Id, user.Id);

        if (!PasswordHasher.Verify(password, user.PasswordHash))
        {
            user.FailedAccessCount++;
            if (user.FailedAccessCount >= _o.LockoutThreshold)
            {
                user.LockoutEndUtc = now + _o.LockoutDuration;
                user.FailedAccessCount = 0;
            }
            await db.SaveChangesAsync();
            return new LoginResult(LoginStatus.InvalidCredentials, tenant.Id, user.Id);
        }

        var role = user.RoleId == null ? null : await db.Roles.FirstOrDefaultAsync(r => r.Id == user.RoleId);
        var needTotp = user.TotpEnabled || role?.RequireTotp == true;
        if (needTotp)
        {
            if (string.IsNullOrEmpty(totpCode)) return new LoginResult(LoginStatus.TotpRequired, tenant.Id, user.Id);
            if (user.TotpSecret == null || !Totp.Verify(user.TotpSecret, totpCode, now))
                return new LoginResult(LoginStatus.InvalidTotp, tenant.Id, user.Id);
        }

        user.FailedAccessCount = 0;
        user.LockoutEndUtc = null;
        await db.SaveChangesAsync();
        return new LoginResult(LoginStatus.Success, tenant.Id, user.Id, user.Email);
    }
}
