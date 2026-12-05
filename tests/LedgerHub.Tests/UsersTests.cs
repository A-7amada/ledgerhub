using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-145
public class UsersTests
{
    private static async Task<(S2Fixture f, Guid t, Guid admin, UserAdministrationService svc, Guid accountant, Guid viewer, Guid adminRole)> Setup()
    {
        var f = new S2Fixture(); var (t, admin, _) = await f.Company("acme");
        await using var db = f.Factory.Create(t);
        var accountant = (await db.Roles.FirstAsync(r => r.Name == "Accountant")).Id;
        var viewer = (await db.Roles.FirstAsync(r => r.Name == "Viewer")).Id;
        var adminRole = (await db.Roles.FirstAsync(r => r.Name == "Admin")).Id;
        return (f, t, admin, new UserAdministrationService(f.Factory, t), accountant, viewer, adminRole);
    }

    [Fact]
    public async Task T1_a_user_is_added_with_a_role_and_can_sign_in()
    {
        var (f, t, _, svc, accountant, _, _) = await Setup(); await using var _f = f;
        var u = await svc.AddAsync("sam", "sam@x.com", accountant, "Sam-pass-1");
        await using var db = f.Factory.Create(t);
        var saved = await db.Users.FirstAsync(x => x.Id == u.Id);
        Assert.Equal(accountant, saved.RoleId);
        Assert.True(saved.IsActive);
        Assert.True(PasswordHasher.Verify("Sam-pass-1", saved.PasswordHash));
        Assert.Contains(await svc.ListAsync(), x => x.UserName == "sam" && x.Role == "Accountant");
        Assert.ThrowsAsync<DomainRuleException>(() => svc.AddAsync("sam", "x@x.com", accountant, "Other-pass-1")).Wait();
        Assert.ThrowsAsync<DomainRuleException>(() => svc.AddAsync("tiny", "t@x.com", accountant, "short")).Wait();
    }

    [Fact]
    public async Task T2_a_role_change_takes_effect_and_is_audited()
    {
        var (f, t, _, svc, accountant, viewer, _) = await Setup(); await using var _f = f;
        var u = await svc.AddAsync("sam", "sam@x.com", accountant, "Sam-pass-1");
        await svc.SetRoleAsync(u.Id, viewer);
        await using var db = f.Factory.Create(t);
        Assert.Equal(viewer, (await db.Users.FirstAsync(x => x.Id == u.Id)).RoleId);
        Assert.True(await db.AuditEntries.AnyAsync(a => a.Action == "user.role" && a.EntityId == u.Id.ToString()));
    }

    [Fact]
    public async Task T3_deactivating_works_but_the_last_admin_cannot_be_removed()
    {
        var (f, t, admin, svc, accountant, _, _) = await Setup(); await using var _f = f;
        var u = await svc.AddAsync("sam", "sam@x.com", accountant, "Sam-pass-1");
        await svc.SetActiveAsync(u.Id, false);
        await using (var db = f.Factory.Create(t))
            Assert.False((await db.Users.FirstAsync(x => x.Id == u.Id)).IsActive);

        // The only admin cannot be deactivated or demoted.
        await Assert.ThrowsAsync<DomainRuleException>(() => svc.SetActiveAsync(admin, false));
        var viewer = (await svc.RolesAsync()).First(r => r.Name == "Viewer").Id;
        await Assert.ThrowsAsync<DomainRuleException>(() => svc.SetRoleAsync(admin, viewer));

        // Once another admin exists, the first one may step down.
        var second = await svc.AddAsync("boss", "b@x.com", (await svc.RolesAsync()).First(r => r.Name == "Admin").Id, "Boss-pass-1");
        await svc.SetActiveAsync(admin, false);
        await using var db2 = f.Factory.Create(t);
        Assert.False((await db2.Users.FirstAsync(x => x.Id == admin)).IsActive);
        Assert.True((await db2.Users.FirstAsync(x => x.Id == second.Id)).IsActive);
    }

    [Fact]
    public async Task T4_a_reset_sets_a_new_password_and_clears_a_lockout()
    {
        var (f, t, _, svc, accountant, _, _) = await Setup(); await using var _f = f;
        var u = await svc.AddAsync("sam", "sam@x.com", accountant, "Sam-pass-1");
        await using (var db = f.Factory.Create(t))
        {
            var row = await db.Users.FirstAsync(x => x.Id == u.Id);
            row.FailedAccessCount = 5; row.LockoutEndUtc = DateTime.UtcNow.AddMinutes(10);
            await db.SaveChangesAsync();
        }
        await svc.ResetPasswordAsync(u.Id, "Fresh-pass-1");
        await using var db2 = f.Factory.Create(t);
        var saved = await db2.Users.FirstAsync(x => x.Id == u.Id);
        Assert.True(PasswordHasher.Verify("Fresh-pass-1", saved.PasswordHash));
        Assert.False(PasswordHasher.Verify("Sam-pass-1", saved.PasswordHash));
        Assert.Null(saved.LockoutEndUtc);
        Assert.Equal(0, saved.FailedAccessCount);
        Assert.True(await db2.AuditEntries.AnyAsync(a => a.Action == "user.reset" && a.EntityId == u.Id.ToString()));
    }

    [Fact]
    public async Task T5_companies_stay_apart()
    {
        var (f, t, _, svc, accountant, _, _) = await Setup(); await using var _f = f;
        await svc.AddAsync("sam", "sam@x.com", accountant, "Sam-pass-1");
        var (t2, _, _) = await f.Company("beta");
        var other = new UserAdministrationService(f.Factory, t2);
        Assert.DoesNotContain(await other.ListAsync(), x => x.UserName == "sam");
        var sam = (await svc.ListAsync()).First(x => x.UserName == "sam");
        await Assert.ThrowsAsync<DomainRuleException>(() => other.SetRoleAsync(sam.Id, accountant));
    }
}
