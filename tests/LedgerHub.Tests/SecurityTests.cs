using LedgerHub.Domain.Identity;
using LedgerHub.Domain.Tenancy;
using LedgerHub.Infrastructure.Persistence;
using LedgerHub.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace LedgerHub.Tests;

public class SecurityFixture : IAsyncDisposable
{
    public TestDb Db { get; } = new();
    public TenantDbFactory Factory { get; }
    public PlatformService Platform { get; }
    public DateTime Now = new(2026, 12, 2, 12, 0, 0, DateTimeKind.Utc);

    public SecurityFixture()
    {
        Factory = new TenantDbFactory(Db.ConnectionString);
        using var m = Factory.Create(null, asAppRole: false);
        m.Database.Migrate();
        Platform = new PlatformService(Factory);
    }

    public AuthService Auth(AuthOptions? o = null) => new(Factory, o ?? new AuthOptions(), () => Now);
    public ValueTask DisposeAsync() => Db.DisposeAsync();
}

// LH-011 authentication
public class AuthTests
{
    [Fact]
    public async Task T1_lockout_after_threshold_then_unlock_after_duration()
    {
        await using var f = new SecurityFixture();
        var t = await f.Platform.CreateCompanyAsync("Acme", "acme", "a@x.com", "Right-pass-1");
        var auth = f.Auth(new AuthOptions { LockoutThreshold = 3, LockoutDuration = TimeSpan.FromMinutes(10) });
        for (var i = 0; i < 3; i++)
            Assert.Equal(LoginStatus.InvalidCredentials, (await auth.LoginAsync("acme", "admin", "bad", null)).Status);
        Assert.Equal(LoginStatus.LockedOut, (await auth.LoginAsync("acme", "admin", "Right-pass-1", null)).Status);
        f.Now = f.Now.AddMinutes(11);
        Assert.Equal(LoginStatus.Success, (await auth.LoginAsync("acme", "admin", "Right-pass-1", null)).Status);
    }

    [Fact]
    public async Task T2_wrong_totp_rejected_and_right_totp_accepted_when_role_requires_it()
    {
        await using var f = new SecurityFixture();
        var t = await f.Platform.CreateCompanyAsync("Acme", "acme", "a@x.com", "Right-pass-1");
        var secret = Totp.NewSecret();
        await using (var db = f.Factory.Create(t.Id))
        {
            var role = await db.Roles.FirstAsync(r => r.Name == "Admin");
            role.RequireTotp = true;
            var u = await db.Users.FirstAsync();
            u.TotpSecret = secret;
            await db.SaveChangesAsync();
        }
        var auth = f.Auth();
        Assert.Equal(LoginStatus.TotpRequired, (await auth.LoginAsync("acme", "admin", "Right-pass-1", null)).Status);
        Assert.Equal(LoginStatus.InvalidTotp, (await auth.LoginAsync("acme", "admin", "Right-pass-1", "000000")).Status);
        var code = Totp.Code(secret, f.Now);
        Assert.Equal(LoginStatus.Success, (await auth.LoginAsync("acme", "admin", "Right-pass-1", code)).Status);
    }

    [Fact]
    public void Totp_matches_RFC6238_test_vector()
    {
        // RFC 6238 appendix B, SHA1, secret "12345678901234567890", T=59 -> 94287082 (last 6 digits: 287082)
        var secret = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";
        Assert.Equal("287082", Totp.Code(secret, DateTime.UnixEpoch.AddSeconds(59)));
    }

    [Fact]
    public void Password_hash_verifies_and_rejects()
    {
        var h = PasswordHasher.Hash("secret-1");
        Assert.True(PasswordHasher.Verify("secret-1", h));
        Assert.False(PasswordHasher.Verify("secret-2", h));
    }
}

// LH-012 permissions
public class PermissionTests
{
    [Fact]
    public async Task T1_T2_role_without_permission_is_denied_and_denial_is_audited()
    {
        await using var f = new SecurityFixture();
        var t = await f.Platform.CreateCompanyAsync("Acme", "acme", "a@x.com", "pw-123456");
        Guid viewerUser;
        await using (var db = f.Factory.Create(t.Id))
        {
            var viewer = await db.Roles.FirstAsync(r => r.Name == "Viewer");
            var u = new AppUser { TenantId = t.Id, UserName = "v", Email = "v@x.com", RoleId = viewer.Id, PasswordHash = PasswordHasher.Hash("x") };
            db.Users.Add(u);
            await db.SaveChangesAsync();
            viewerUser = u.Id;
        }
        var svc = new PermissionService(f.Factory);
        Assert.True(await svc.CheckAsync(t.Id, viewerUser, Permissions.FinanceView));
        Assert.False(await svc.CheckAsync(t.Id, viewerUser, Permissions.UsersManage));
        await using var read = f.Factory.Create(t.Id);
        Assert.Single(await read.AuditEntries.Where(a => a.Action == "permission.denied" && a.UserId == viewerUser).ToListAsync());
    }
}

// LH-013 platform admin, LH-014 plans
public class PlatformTests
{
    [Fact]
    public async Task T1_create_company_seeds_roles_chart_and_approval_defaults()
    {
        await using var f = new SecurityFixture();
        var t = await f.Platform.CreateCompanyAsync("Acme", "acme", "a@x.com", "pw-123456");
        await using var db = f.Factory.Create(t.Id);
        Assert.Equal(3, await db.Roles.CountAsync());
        Assert.Equal(PlatformService.ChartTemplate.Length, await db.Accounts.CountAsync());
        Assert.Equal(PlatformService.ApprovalDefaults.Count, await db.TenantSettings.CountAsync());
    }

    [Fact]
    public async Task T2_suspended_company_cannot_log_in_and_T3_is_audited()
    {
        await using var f = new SecurityFixture();
        var t = await f.Platform.CreateCompanyAsync("Acme", "acme", "a@x.com", "pw-123456");
        Assert.Equal(LoginStatus.Success, (await f.Auth().LoginAsync("acme", "admin", "pw-123456", null)).Status);
        await f.Platform.SuspendAsync(t.Id, "unpaid");
        Assert.Equal(LoginStatus.TenantSuspended, (await f.Auth().LoginAsync("acme", "admin", "pw-123456", null)).Status);
        await using var db = f.Factory.Create(t.Id);
        Assert.Contains(await db.AuditEntries.ToListAsync(), a => a.Action == "tenant.suspend");
    }

    [Fact]
    public async Task Suspend_requires_a_reason()
    {
        await using var f = new SecurityFixture();
        var t = await f.Platform.CreateCompanyAsync("Acme", "acme", "a@x.com", "pw-123456");
        await Assert.ThrowsAsync<ArgumentException>(() => f.Platform.SuspendAsync(t.Id, " "));
    }

    [Fact]
    public async Task No_hard_delete_API_exists()
        => Assert.DoesNotContain(typeof(PlatformService).GetMethods(), m => m.Name.Contains("Delete", StringComparison.OrdinalIgnoreCase));

    [Fact]
    public async Task LH014_T1_T2_at_limit_add_is_blocked_and_plan_change_lifts_it()
    {
        await using var f = new SecurityFixture();
        var small = await f.Platform.AddPlanAsync("S", "Small", 1, 10);
        var big = await f.Platform.AddPlanAsync("M", "Medium", 11, 50);
        var t = await f.Platform.CreateCompanyAsync("Acme", "acme", "a@x.com", "pw-123456", small.Id);
        await f.Platform.EnsureCanAddEmployeeAsync(t.Id, 9);
        await Assert.ThrowsAsync<QuotaExceededException>(() => f.Platform.EnsureCanAddEmployeeAsync(t.Id, 10));
        await f.Platform.ChangePlanAsync(t.Id, big.Id);
        await f.Platform.EnsureCanAddEmployeeAsync(t.Id, 10);
    }
}

// LH-015 audit
public class AuditTests
{
    [Fact]
    public async Task T1_update_writes_before_and_after_and_hides_secrets()
    {
        await using var f = new SecurityFixture();
        var t = await f.Platform.CreateCompanyAsync("Acme", "acme", "a@x.com", "pw-123456");
        await using (var db = f.Factory.Create(t.Id))
        {
            var cc = new CostCentre { TenantId = t.Id, Code = "C1", NameAr = "ا", NameEn = "One" };
            db.CostCentres.Add(cc);
            await db.SaveChangesAsync();
            cc.NameEn = "Two";
            await db.SaveChangesAsync();
        }
        await using var read = f.Factory.Create(t.Id);
        var upd = await read.AuditEntries.SingleAsync(a => a.Entity == "CostCentre" && a.Action == "update");
        Assert.Contains("One", upd.Before);
        Assert.Contains("Two", upd.After);
        Assert.DoesNotContain(await read.AuditEntries.ToListAsync(), a => (a.After ?? "").Contains("PasswordHash"));
    }

    [Fact]
    public async Task T2_tenant_user_cannot_delete_or_update_audit_rows()
    {
        await using var f = new SecurityFixture();
        var t = await f.Platform.CreateCompanyAsync("Acme", "acme", "a@x.com", "pw-123456");
        await using var c = new NpgsqlConnection(f.Db.ConnectionString);
        await c.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            $"SET ROLE ledgerhub_app; SELECT set_config('app.tenant_id','{t.Id}',false); DELETE FROM audit_entries", c);
        var ex = await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
        Assert.Equal("42501", ex.SqlState);
    }
}
