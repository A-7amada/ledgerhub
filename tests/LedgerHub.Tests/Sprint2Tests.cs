using LedgerHub.Domain.Master;
using LedgerHub.Domain.Workflow;
using LedgerHub.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

public class S2Fixture : SecurityFixture
{
    public async Task<(Guid tenant, Guid admin, Guid adminRole)> Company(string name = "acme")
    {
        var t = await Platform.CreateCompanyAsync(name, name, "a@x.com", "Right-pass-1");
        await using var db = Factory.Create(t.Id);
        var u = await db.Users.FirstAsync(x => x.UserName == "admin");
        return (t.Id, u.Id, u.RoleId!.Value);
    }

    public async Task<Guid> User(Guid tenant, string name, Guid? role)
    {
        await using var db = Factory.Create(tenant);
        var u = new LedgerHub.Domain.Identity.AppUser { TenantId = tenant, UserName = name, Email = name + "@x.com", RoleId = role, PasswordHash = "x" };
        db.Users.Add(u);
        await db.SaveChangesAsync();
        return u.Id;
    }

    public async Task<Guid> Role(Guid tenant, string name)
    {
        await using var db = Factory.Create(tenant);
        var r = new LedgerHub.Domain.Identity.Role { TenantId = tenant, Name = name };
        db.Roles.Add(r);
        await db.SaveChangesAsync();
        return r.Id;
    }
}

// LH-020
public class OrganizationTests
{
    [Fact]
    public async Task T1_duplicate_code_rejected()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        var o = new OrganizationService(f.Factory, t);
        await o.AddCostCentreAsync("CC1", "أ", "A");
        await Assert.ThrowsAsync<DomainRuleException>(() => o.AddCostCentreAsync("CC1", "ب", "B"));
    }

    [Fact]
    public async Task T2_used_cost_centre_can_only_be_deactivated()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        var o = new OrganizationService(f.Factory, t);
        var root = await o.AddCostCentreAsync("R", "ر", "Root");
        var child = await o.AddCostCentreAsync("R1", "ر1", "Child", root.Id);
        await Assert.ThrowsAsync<DomainRuleException>(() => o.DeleteCostCentreAsync(root.Id)); // has children
        await using (var db = f.Factory.Create(t)) { (await db.CostCentres.FirstAsync(x => x.Id == child.Id)).IsUsed = true; await db.SaveChangesAsync(); }
        await Assert.ThrowsAsync<DomainRuleException>(() => o.DeleteCostCentreAsync(child.Id));
        await o.DeactivateCostCentreAsync(child.Id);
        Assert.False((await o.TreeAsync()).First(x => x.Id == child.Id).IsActive);
    }

    [Fact]
    public async Task T3_other_tenant_cannot_see_tree()
    {
        await using var f = new S2Fixture(); var (a, _, _) = await f.Company("a"); var (b, _, _) = await f.Company("b");
        await new OrganizationService(f.Factory, a).AddCostCentreAsync("X", "س", "X");
        Assert.Empty(await new OrganizationService(f.Factory, b).TreeAsync());
        Assert.Single(await new OrganizationService(f.Factory, a).TreeAsync());
    }
}

// LH-021
public class ChartTests
{
    [Fact]
    public async Task T1_seed_count_matches_template()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        await using var db = f.Factory.Create(t);
        Assert.Equal(PlatformService.ChartTemplateCount, await db.Accounts.CountAsync());
        Assert.Equal(PlatformService.GroupTemplate.Length, await db.Accounts.CountAsync(a => !a.IsPosting));
    }

    [Fact]
    public async Task T2_cannot_post_to_group_account_but_can_to_posting_account()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        var c = new ChartService(f.Factory, t);
        await Assert.ThrowsAsync<DomainRuleException>(() => c.EnsurePostableAsync("1"));
        await c.EnsurePostableAsync("1000");
    }

    [Fact]
    public async Task T3_code_uniqueness_and_per_tenant_edit()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        var c = new ChartService(f.Factory, t);
        await Assert.ThrowsAsync<DomainRuleException>(() => c.AddAccountAsync("1000", "x", "x", "Asset"));
        await c.AddAccountAsync("1020", "بنك2", "Bank", "Asset");
    }
}

// LH-022
public class ItemTests
{
    [Fact]
    public async Task T1_unit_conversion_both_directions()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        var s = new ItemService(f.Factory, t);
        var box = await s.AddUnitAsync("BOX", "Box"); var pc = await s.AddUnitAsync("PC", "Piece");
        await s.AddConversionAsync(box.Id, pc.Id, 12m);
        Assert.Equal(24m, await s.ConvertAsync(2, box.Id, pc.Id));
        Assert.Equal(1m, await s.ConvertAsync(12, pc.Id, box.Id));
    }

    [Theory] [InlineData(0)] [InlineData(-1)]
    public async Task T2_invalid_factor_rejected(int factor)
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        var s = new ItemService(f.Factory, t);
        var a = await s.AddUnitAsync("A", "A"); var b = await s.AddUnitAsync("B", "B");
        await Assert.ThrowsAsync<DomainRuleException>(() => s.AddConversionAsync(a.Id, b.Id, factor));
    }

    [Fact]
    public async Task T3_tax_rate_change_is_dated()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        var s = new ItemService(f.Factory, t);
        var vat = await s.AddTaxCodeAsync("VAT14", "VAT", "VAT", 0.14m, new DateOnly(2020, 1, 1));
        await s.AddTaxRateAsync(vat.Id, new DateOnly(2027, 1, 1), 0.15m);
        Assert.Equal(0.14m, await s.RateOnAsync(vat.Id, new DateOnly(2026, 12, 31)));
        Assert.Equal(0.15m, await s.RateOnAsync(vat.Id, new DateOnly(2027, 1, 1)));
    }

    [Fact]
    public async Task Item_keeps_optional_eta_code()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        var s = new ItemService(f.Factory, t);
        var u = await s.AddUnitAsync("PC", "Piece");
        var i = await s.AddItemAsync("I1", "صنف", "Item", u.Id, null);
        Assert.Null(i.EtaCode);
    }
}

// LH-023
public class PartyTests
{
    [Theory] [InlineData("12345678")] [InlineData("1234567890")] [InlineData("12345678a")]
    public async Task T1_invalid_tax_id(string id)
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        await Assert.ThrowsAsync<DomainRuleException>(() => new PartyService(f.Factory, t).AddAsync("Customer", "C1", "X", id, 0, 0));
    }

    [Fact]
    public async Task T2_duplicate_tax_id_warns_and_T3_credit_limit_stored()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        var s = new PartyService(f.Factory, t);
        var first = await s.AddAsync("Customer", "C1", "X", "123456789", 5000.50m, 30);
        Assert.Null(first.Warning);
        var second = await s.AddAsync("Supplier", "S1", "Y", "123456789", 0, 0);
        Assert.NotNull(second.Warning);
        await using var db = f.Factory.Create(t);
        Assert.Equal(5000.50m, (await db.Parties.FirstAsync(p => p.Code == "C1")).CreditLimit);
        await s.AddContactAsync(first.Party.Id, "Sara", "010", null, "Cairo");
    }
}

// LH-026
public class CurrencyTests
{
    [Fact]
    public async Task T1_rate_lookup_by_date_and_T2_missing_rate_blocks()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        var s = new CurrencyService(f.Factory, t);
        await s.SetRateAsync("USD", new DateOnly(2026, 12, 1), 48m);
        await s.SetRateAsync("USD", new DateOnly(2026, 12, 10), 49.5m);
        Assert.Equal(48m, await s.RateOnAsync("USD", new DateOnly(2026, 12, 5)));
        Assert.Equal(49.5m, await s.RateOnAsync("USD", new DateOnly(2026, 12, 10)));
        Assert.Equal(1m, await s.RateOnAsync("EGP", new DateOnly(2026, 12, 5)));
        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => s.RateOnAsync("EUR", new DateOnly(2026, 12, 5)));
        Assert.Contains("EUR", ex.Message);
        await Assert.ThrowsAsync<DomainRuleException>(() => s.RateOnAsync("USD", new DateOnly(2026, 11, 1)));
    }
}

// LH-024, LH-027, LH-028
public class ApprovalTests
{
    [Fact]
    public async Task T1_threshold_routes_to_correct_chain()
    {
        await using var f = new S2Fixture(); var (t, admin, adminRole) = await f.Company();
        var mgr = await f.Role(t, "Manager");
        var a = new ApprovalService(f.Factory, t, null, () => f.Now);
        var small = await a.AddChainAsync("bill", 0, 10000, (1, mgr, null));
        var big = await a.AddChainAsync("bill", 10000, null, (1, mgr, null), (2, adminRole, null));
        var req = await f.User(t, "req", null);
        Assert.Equal(small.Id, (await a.SubmitAsync("bill", Guid.NewGuid(), 9999.99m, req))!.ChainId);
        Assert.Equal(big.Id, (await a.SubmitAsync("bill", Guid.NewGuid(), 10000m, req))!.ChainId);
        Assert.Null(await a.SubmitAsync("journal", Guid.NewGuid(), 5m, req));
    }

    [Fact]
    public async Task T2_self_approval_blocked_and_multi_step_completes()
    {
        await using var f = new S2Fixture(); var (t, admin, adminRole) = await f.Company();
        var mgr = await f.Role(t, "Manager");
        var m1 = await f.User(t, "m1", mgr);
        var a = new ApprovalService(f.Factory, t, null, () => f.Now);
        await a.AddChainAsync("bill", 0, null, (1, mgr, null), (2, adminRole, null));
        var r = (await a.SubmitAsync("bill", Guid.NewGuid(), 50m, m1))!;
        await Assert.ThrowsAsync<DomainRuleException>(() => a.ApproveAsync(r.Id, m1)); // requester is also a manager
        var m2 = await f.User(t, "m2", mgr);
        Assert.Equal(ApprovalStatus.Pending, (await a.ApproveAsync(r.Id, m2)).Status);
        await Assert.ThrowsAsync<DomainRuleException>(() => a.ApproveAsync(r.Id, m2)); // step 2 needs admin
        Assert.Equal(ApprovalStatus.Approved, (await a.ApproveAsync(r.Id, admin)).Status);
    }

    [Fact]
    public async Task Parallel_steps_need_everyone()
    {
        await using var f = new S2Fixture(); var (t, admin, adminRole) = await f.Company();
        var mgr = await f.Role(t, "Manager");
        var m = await f.User(t, "m", mgr); var req = await f.User(t, "req", null);
        var a = new ApprovalService(f.Factory, t, null, () => f.Now);
        await a.AddChainAsync("bill", 0, null, (1, mgr, null), (1, adminRole, null));
        var r = (await a.SubmitAsync("bill", Guid.NewGuid(), 50m, req))!;
        Assert.Equal(ApprovalStatus.Pending, (await a.ApproveAsync(r.Id, m)).Status);
        Assert.Equal(ApprovalStatus.Approved, (await a.ApproveAsync(r.Id, admin)).Status);
    }

    [Fact]
    public async Task T3_reject_returns_to_requester_with_reason_and_T4_audit_written()
    {
        await using var f = new S2Fixture(); var (t, admin, adminRole) = await f.Company();
        var req = await f.User(t, "req", null);
        var a = new ApprovalService(f.Factory, t, null, () => f.Now);
        await a.AddChainAsync("bill", 0, null, (1, adminRole, null));
        var r = (await a.SubmitAsync("bill", Guid.NewGuid(), 50m, req))!;
        await Assert.ThrowsAsync<DomainRuleException>(() => a.RejectAsync(r.Id, admin, " "));
        var done = await a.RejectAsync(r.Id, admin, "Wrong amount");
        Assert.Equal(ApprovalStatus.Rejected, done.Status);
        Assert.Equal("Wrong amount", done.RejectReason);
        await Assert.ThrowsAsync<DomainRuleException>(() => a.ApproveAsync(r.Id, admin));
        await using var db = f.Factory.Create(t);
        Assert.True(await db.AuditEntries.AnyAsync(x => x.Action == "approval.rejected"));
        Assert.True(await db.AuditEntries.AnyAsync(x => x.Entity == "ApprovalRequest" && x.Action == "create"));
    }

    [Fact]
    public async Task LH027_T1_delegate_sees_item_only_in_range()
    {
        await using var f = new S2Fixture(); var (t, admin, adminRole) = await f.Company();
        var req = await f.User(t, "req", null); var deputy = await f.User(t, "deputy", null);
        var a = new ApprovalService(f.Factory, t, null, () => f.Now);
        await a.AddChainAsync("bill", 0, null, (1, adminRole, null));
        var r = (await a.SubmitAsync("bill", Guid.NewGuid(), 50m, req))!;
        Assert.Empty(await a.InboxAsync(deputy));
        await a.AddDelegationAsync(admin, deputy, f.Now.AddDays(-1), f.Now.AddDays(1));
        Assert.Single(await a.InboxAsync(deputy));
        Assert.Equal(ApprovalStatus.Approved, (await a.ApproveAsync(r.Id, deputy)).Status);
        f.Now = f.Now.AddDays(5);
        Assert.Empty(await a.InboxAsync(deputy));
    }

    [Fact]
    public async Task LH027_T2_T3_reminder_then_escalation_at_configured_limits()
    {
        await using var f = new S2Fixture(); var (t, admin, adminRole) = await f.Company();
        var mgr = await f.Role(t, "Manager"); var m = await f.User(t, "m", mgr); var req = await f.User(t, "req", null);
        f.Now = new DateTime(2026, 12, 6, 8, 0, 0, DateTimeKind.Utc); // Sunday
        var a = new ApprovalService(f.Factory, t, null, () => f.Now);
        await a.AddChainAsync("bill", 0, null, (1, mgr, null));
        var r = (await a.SubmitAsync("bill", Guid.NewGuid(), 50m, req))!;
        Assert.Equal((0, 0), await a.ProcessRemindersAsync());
        f.Now = f.Now.AddHours(24);
        Assert.Equal((1, 0), await a.ProcessRemindersAsync());
        Assert.Equal((0, 0), await a.ProcessRemindersAsync());
        f.Now = f.Now.AddHours(24); // Tuesday 08:00, 48 business hours
        Assert.Equal((0, 1), await a.ProcessRemindersAsync());
        Assert.Equal(ApprovalStatus.Approved, (await a.ApproveAsync(r.Id, admin)).Status); // escalated role may act
    }

    [Fact]
    public void Business_hours_skip_friday_and_saturday()
    {
        var thu = new DateTime(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(12, BusinessTime.Hours(thu, thu.AddHours(36))); // Thu 12:00 to Sat 00:00 counts 12, then weekend
    }

    [Fact]
    public async Task LH028_T1_violation_blocked_T2_rule_off_allows()
    {
        await using var f = new S2Fixture(); var (t, admin, _) = await f.Company();
        var sod = new SodService(f.Factory, t);
        var doc = Guid.NewGuid();
        var rule = await sod.AddRuleAsync("approve", "pay");
        await sod.RecordAsync("bill", doc, admin, "approve");
        await Assert.ThrowsAsync<DomainRuleException>(() => sod.CheckAsync("bill", doc, admin, "pay"));
        await sod.SetEnabledAsync(rule.Id, false);
        await sod.CheckAsync("bill", doc, admin, "pay");
    }
}

// LH-025
public class JobQueueTests
{
    [Fact]
    public async Task T1_retry_with_backoff_then_success()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        var now = f.Now; var calls = 0;
        var q = new JobQueue(f.Factory, t, () => now);
        await q.EnqueueAsync("x");
        var h = new Dictionary<string, Func<Job, Task>> { ["x"] = _ => ++calls < 3 ? throw new Exception("boom") : Task.CompletedTask };
        Assert.True(await q.RunNextAsync(h));
        Assert.False(await q.RunNextAsync(h));       // backing off
        now = now.AddMinutes(1); Assert.True(await q.RunNextAsync(h));
        now = now.AddMinutes(5); Assert.True(await q.RunNextAsync(h));
        Assert.Equal(3, calls);
        Assert.False(await q.RunNextAsync(h));
        Assert.Empty(await q.DeadLettersAsync());
    }

    [Fact]
    public async Task T2_poison_job_lands_in_dead_letter_and_T3_correlation_id_logged()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        var now = f.Now; var log = new List<string>();
        var q = new JobQueue(f.Factory, t, () => now, log.Add);
        var j = await q.EnqueueAsync("poison", "{}", maxAttempts: 2);
        var h = new Dictionary<string, Func<Job, Task>> { ["poison"] = _ => throw new Exception("always") };
        await q.RunNextAsync(h);
        now = now.AddHours(1); await q.RunNextAsync(h);
        var dead = await q.DeadLettersAsync();
        Assert.Single(dead);
        Assert.Equal("always", dead[0].LastError);
        Assert.All(log, l => Assert.Contains(j.CorrelationId, l));
        Assert.Equal(2, log.Count);
    }
}
