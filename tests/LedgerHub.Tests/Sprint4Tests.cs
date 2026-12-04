using System.Text.Json;
using LedgerHub.Domain.Master;
using LedgerHub.Domain.Workflow;
using LedgerHub.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace LedgerHub.Tests;

public class S4Fixture : S2Fixture
{
    public FieldCrypto Crypto = new(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
    public EmployeeService Emp(Guid t) => new(Factory, t, Crypto);
}

public class EmployeeTests
{
    static readonly DateOnly D = new(2026, 1, 1);

    [Fact]
    public async Task T1_encrypted_columns_not_readable_in_db()
    {
        await using var f = new S4Fixture(); var (t, _, _) = await f.Company();
        var e = await f.Emp(t).AddAsync("E1", "أحمد", "Ahmed", "29001011234567", "EG380019000500000000263180002", D, 5000);
        await using var c = new NpgsqlConnection(f.Db.ConnectionString);
        await c.OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT national_id_enc || '|' || iban_enc FROM employees", c);
        var raw = (string)(await cmd.ExecuteScalarAsync())!;
        Assert.DoesNotContain("29001011234567", raw); Assert.DoesNotContain("EG38", raw);
        Assert.Equal("29001011234567", f.Emp(t).NationalId(e));
        var wrong = new EmployeeService(f.Factory, t, new FieldCrypto(new byte[32]));
        Assert.ThrowsAny<Exception>(() => wrong.NationalId(e));
    }

    [Fact]
    public async Task T2_plan_cap_blocks()
    {
        await using var f = new S4Fixture(); var (t, _, _) = await f.Company();
        var plan = await f.Platform.AddPlanAsync("S", "Small", 1, 2);
        await f.Platform.ChangePlanAsync(t, plan.Id);
        var s = f.Emp(t);
        await s.AddAsync("E1", "أ", "A", null, null, D, 1); await s.AddAsync("E2", "ب", "B", null, null, D, 1);
        await Assert.ThrowsAsync<QuotaExceededException>(() => s.AddAsync("E3", "ج", "C", null, null, D, 1));
    }

    [Fact]
    public async Task T3_assignment_history_kept()
    {
        await using var f = new S4Fixture(); var (t, _, _) = await f.Company();
        var o = new OrganizationService(f.Factory, t);
        var a = await o.AddCostCentreAsync("A", "أ", "A"); var b = await o.AddCostCentreAsync("B", "ب", "B");
        var s = f.Emp(t); var e = await s.AddAsync("E1", "أ", "A", null, null, D, 1);
        await s.AssignAsync(e.Id, a.Id, D); await s.AssignAsync(e.Id, b.Id, new DateOnly(2026, 6, 1));
        var h = await s.HistoryAsync(e.Id);
        Assert.Equal(2, h.Count);
        Assert.Equal(new DateOnly(2026, 5, 31), h[0].ToDate); Assert.Null(h[1].ToDate);
    }
}

public class AttendanceTests
{
    [Fact]
    public async Task T1_duplicate_punch_ignored_T2_overtime_and_flags()
    {
        await using var f = new S4Fixture(); var (t, _, _) = await f.Company();
        var e = await f.Emp(t).AddAsync("E1", "أ", "A", null, null, new DateOnly(2026, 1, 1), 1);
        var a = new AttendanceService(f.Factory, t);
        var shift = await a.AddShiftAsync("Day", new TimeOnly(9, 0), new TimeOnly(17, 0), 10);
        var day = new DateTime(2026, 12, 6);
        var r = await a.ImportPunchesAsync(new[] { (e.Id, day.AddHours(9).AddMinutes(25), "ZK1"), (e.Id, day.AddHours(9).AddMinutes(25), "ZK1"), (e.Id, day.AddHours(18).AddMinutes(30), "ZK1") });
        Assert.Equal((2, 1), r);
        Assert.Equal((0, 2), await a.ImportPunchesAsync(new[] { (e.Id, day.AddHours(9).AddMinutes(25), "ZK1"), (e.Id, day.AddHours(18).AddMinutes(30), "ZK1") }) is var x ? (x.added, x.ignored) : default);
        var d = await a.EvaluateAsync(e.Id, DateOnly.FromDateTime(day), shift);
        Assert.True(d.Late); Assert.False(d.Early); Assert.Equal(90, d.OvertimeMinutes);
    }

    [Fact]
    public async Task T3_manual_needs_reason_and_second_person_approval()
    {
        await using var f = new S4Fixture(); var (t, admin, _) = await f.Company();
        var other = await f.User(t, "boss", null);
        var e = await f.Emp(t).AddAsync("E1", "أ", "A", null, null, new DateOnly(2026, 1, 1), 1);
        var a = new AttendanceService(f.Factory, t);
        var shift = await a.AddShiftAsync("Day", new TimeOnly(9, 0), new TimeOnly(17, 0));
        await Assert.ThrowsAsync<DomainRuleException>(() => a.EnterManualAsync(e.Id, new DateOnly(2026, 12, 6), new TimeOnly(9, 0), new TimeOnly(17, 0), "", admin));
        var m = await a.EnterManualAsync(e.Id, new DateOnly(2026, 12, 6), new TimeOnly(9, 0), new TimeOnly(17, 0), "device down", admin);
        Assert.False((await a.EvaluateAsync(e.Id, new DateOnly(2026, 12, 6), shift)).HasPunches);
        await Assert.ThrowsAsync<DomainRuleException>(() => a.ApproveManualAsync(m.Id, admin));
        await a.ApproveManualAsync(m.Id, other);
        Assert.True((await a.EvaluateAsync(e.Id, new DateOnly(2026, 12, 6), shift)).HasPunches);
    }
}

public class LeaveTests
{
    [Fact]
    public async Task T1_accrual_T2_insufficient_blocked_T3_carry_over()
    {
        await using var f = new S4Fixture(); var (t, admin, _) = await f.Company();
        var e = await f.Emp(t).AddAsync("E1", "أ", "A", null, null, new DateOnly(2026, 1, 1), 1);
        var s = new LeaveService(f.Factory, t);
        var lt = await s.AddTypeAsync("AL", "Annual", 21, 5);
        await s.AccrueAsync(e.Id, lt.Id, 2026);
        Assert.Equal(21m, await s.BalanceAsync(e.Id, lt.Id));
        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => s.RequestAsync(e.Id, lt.Id, new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 30), admin));
        Assert.Contains("Insufficient", ex.Message);
        var r = await s.RequestAsync(e.Id, lt.Id, new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 4), admin);
        Assert.Equal("Approved", r.Status); Assert.Equal(17m, await s.BalanceAsync(e.Id, lt.Id));
        await s.CarryOverAsync(e.Id, lt.Id, 2026);
        Assert.Equal(5m, await s.BalanceAsync(e.Id, lt.Id));
        await s.AccrueAsync(e.Id, lt.Id, 2027);
        Assert.Equal(26m, await s.BalanceAsync(e.Id, lt.Id));
    }

    [Fact]
    public async Task Leave_with_approval_chain_waits_for_approval()
    {
        await using var f = new S4Fixture(); var (t, admin, adminRole) = await f.Company();
        var req = await f.User(t, "req", null);
        var e = await f.Emp(t).AddAsync("E1", "أ", "A", null, null, new DateOnly(2026, 1, 1), 1);
        await new ApprovalService(f.Factory, t).AddChainAsync("leave", 0, null, (1, adminRole, null));
        var s = new LeaveService(f.Factory, t);
        var lt = await s.AddTypeAsync("AL", "Annual", 21, 5); await s.AccrueAsync(e.Id, lt.Id, 2026);
        var r = await s.RequestAsync(e.Id, lt.Id, new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 2), req);
        Assert.Equal("Pending", r.Status); Assert.Equal(21m, await s.BalanceAsync(e.Id, lt.Id));
        await Assert.ThrowsAsync<DomainRuleException>(() => s.FinalizeAsync(r.Id));
        await new ApprovalService(f.Factory, t).ApproveAsync(r.ApprovalRequestId!.Value, admin);
        await s.FinalizeAsync(r.Id);
        Assert.Equal(19m, await s.BalanceAsync(e.Id, lt.Id));
    }
}

public class PayrollTests
{
    [Fact]
    public void T1_net_pay_fixed_example()
    {
        var s = new PayrollSettings(0.11m, 0.1875m, 2000m, 14500m, 0.10m, 1000m, 1.35m);
        var c = PayrollService.Calculate(s, 10000m, 2000m, 500m, 300m);
        // gross 12500; insurable min(12000,14500)=12000; ins 1320; employer 2250; tax (12500-1320-1000)*0.10 = 1018.00; net 12500-1320-1018-300 = 9862
        Assert.Equal((12500m, 1320m, 2250m, 1018m, 9862m), c);
    }

    [Fact]
    public async Task T2_snapshot_unchanged_after_settings_change_and_T3_preparer_cannot_approve()
    {
        await using var f = new S4Fixture(); var (t, admin, _) = await f.Company();
        var boss = await f.User(t, "boss", null);
        var e = await f.Emp(t).AddAsync("E1", "أ", "A", null, null, new DateOnly(2026, 1, 1), 10000m);
        var pay = new PayrollService(f.Factory, t);
        await pay.SetSettingAsync("payroll.tax.rate", 0.1m);
        var run = await pay.PrepareAsync(2026, 12, admin);
        await Assert.ThrowsAsync<DomainRuleException>(() => pay.ApproveAsync(run.Id, admin));
        await pay.ApproveAsync(run.Id, boss);
        await pay.SetSettingAsync("payroll.tax.rate", 0.5m);
        await Assert.ThrowsAsync<DomainRuleException>(() => pay.RecalculateAsync(run.Id));
        await using var db = f.Factory.Create(t);
        var stored = await db.PayrollRuns.FirstAsync(r => r.Id == run.Id);
        Assert.Equal(0.1m, JsonDocument.Parse(stored.SettingsSnapshot).RootElement.GetProperty("TaxRate").GetDecimal());
        var line = await db.PayrollLines.FirstAsync(l => l.RunId == run.Id);
        Assert.Equal(Math.Round((10000m - 1100m) * 0.1m, 2), line.Tax);
        await Assert.ThrowsAsync<DomainRuleException>(() => pay.PrepareAsync(2026, 12, admin));
    }

    [Fact]
    public async Task Payroll_includes_overtime_allowance_cost_centre_and_loan_deduction()
    {
        await using var f = new S4Fixture(); var (t, admin, _) = await f.Company();
        var cc = await new OrganizationService(f.Factory, t).AddCostCentreAsync("A", "أ", "A");
        var es = f.Emp(t); var e = await es.AddAsync("E1", "أ", "A", null, null, new DateOnly(2026, 1, 1), 7200m);
        await es.AssignAsync(e.Id, cc.Id, new DateOnly(2026, 1, 1)); await es.AddAllowanceAsync(e.Id, "Transport", 300m);
        var loans = new LoanService(f.Factory, t); await loans.CreateAsync(e.Id, 1000m, 4, 2026, 12);
        var run = await new PayrollService(f.Factory, t).PrepareAsync(2026, 12, admin, new Dictionary<Guid, decimal> { [e.Id] = 10m });
        await using var db = f.Factory.Create(t);
        var l = await db.PayrollLines.FirstAsync(x => x.RunId == run.Id);
        Assert.Equal(cc.Id, l.CostCentreId);
        Assert.Equal(300m, l.Allowances);
        Assert.Equal(Math.Round(10m * (7200m / 30 / 8) * 1.35m, 2), l.Overtime);
        Assert.Equal(250m, l.LoanDeduction);
    }
}

public class LoanTests
{
    [Fact]
    public async Task T1_schedule_T2_deduction_marks_paid_T3_early_settle()
    {
        await using var f = new S4Fixture(); var (t, admin, _) = await f.Company();
        var boss = await f.User(t, "boss", null);
        var e = await f.Emp(t).AddAsync("E1", "أ", "A", null, null, new DateOnly(2026, 1, 1), 5000m);
        var ls = new LoanService(f.Factory, t);
        var loan = await ls.CreateAsync(e.Id, 1000m, 3, 2026, 11);
        var sch = await ls.ScheduleAsync(loan.Id);
        Assert.Equal(new[] { 333.33m, 333.33m, 333.34m }, sch.Select(x => x.Amount));
        Assert.Equal((2026, 12), (sch[1].Year, sch[1].Month));
        var pay = new PayrollService(f.Factory, t);
        var run = await pay.PrepareAsync(2026, 11, admin);
        await pay.ApproveAsync(run.Id, boss);
        sch = await ls.ScheduleAsync(loan.Id);
        Assert.Equal("Paid", sch[0].Status);
        Assert.Equal(666.67m, await ls.SettleEarlyAsync(loan.Id));
        Assert.All((await ls.ScheduleAsync(loan.Id)).Skip(1), i => Assert.Equal("Settled", i.Status));
    }
}

public class IntegrationTests
{
    static string Body(string id, string type, object data) => JsonSerializer.Serialize(new { id, type, data });

    static async Task<(S4Fixture f, Guid t, IntegrationService svc, PairingResult link)> Linked(Func<DateTime>? now = null)
    {
        var f = new S4Fixture(); var (t, _, _) = await f.Company();
        var svc = new IntegrationService(f.Factory, f.Crypto, now);
        var code = await svc.CreatePairingCodeAsync(t);
        return (f, t, svc, await svc.PairAsync(code, "ph-company-1"));
    }

    [Fact]
    public async Task LH130_T1_valid_T2_reused_code_T3_unlinked_call_rejected()
    {
        await using var f = new S4Fixture(); var (t, _, _) = await f.Company();
        var svc = new IntegrationService(f.Factory, f.Crypto);
        var code = await svc.CreatePairingCodeAsync(t);
        await Assert.ThrowsAsync<DomainRuleException>(() => svc.PairAsync("wrong", "x"));
        var link = await svc.PairAsync(code, "ph-1");
        Assert.NotEmpty(link.ApiKey);
        await Assert.ThrowsAsync<DomainRuleException>(() => svc.PairAsync(code, "ph-1"));
        await using var db = f.Factory.Create(t);
        Assert.True(await db.AuditEntries.AnyAsync(a => a.Action == "integration.pair"));
        var body = Body("e1", "costcentre.upsert", new { code = "X", nameAr = "س", nameEn = "X" });
        Assert.Equal(WebhookOutcome.Unauthorized, await svc.ReceiveAsync("nokey", "nokey", Sign.Hmac("s", body), body));
        Assert.Equal(WebhookOutcome.Unauthorized, await svc.ReceiveAsync(link.KeyId, "wrong-api-key", Sign.Hmac(link.SigningSecret, body), body));
    }

    [Fact]
    public async Task Expired_pairing_code_rejected()
    {
        await using var f = new S4Fixture(); var (t, _, _) = await f.Company();
        var now = DateTime.UtcNow;
        var svc = new IntegrationService(f.Factory, f.Crypto, () => now);
        var code = await svc.CreatePairingCodeAsync(t);
        now = now.AddHours(25);
        await Assert.ThrowsAsync<DomainRuleException>(() => svc.PairAsync(code, "x"));
    }

    [Fact]
    public async Task LH131_T1_bad_hmac_T2_duplicate_ignored_T3_poison_reaches_dlq()
    {
        var (f, t, svc, link) = await Linked(); await using var _ = f;
        var good = Body("e1", "costcentre.upsert", new { code = "X", nameAr = "س", nameEn = "X" });
        Assert.Equal(WebhookOutcome.BadSignature, await svc.ReceiveAsync(link.KeyId, link.ApiKey, "deadbeef", good));
        Assert.Equal(WebhookOutcome.Accepted, await svc.ReceiveAsync(link.KeyId, link.ApiKey, Sign.Hmac(link.SigningSecret, good), good));
        Assert.Equal(WebhookOutcome.Duplicate, await svc.ReceiveAsync(link.KeyId, link.ApiKey, Sign.Hmac(link.SigningSecret, good), good));
        var poison = Body("e2", "nonsense.type", new { });
        Assert.Equal(WebhookOutcome.Accepted, await svc.ReceiveAsync(link.KeyId, link.ApiKey, Sign.Hmac(link.SigningSecret, poison), poison));

        var now = DateTime.UtcNow.AddMinutes(1);
        var q = new JobQueue(f.Factory, t, () => now);
        var handlers = new Dictionary<string, Func<LedgerHub.Domain.Workflow.Job, Task>> { ["webhook.process"] = svc.ProcessHandler(t), ["outbox.publish"] = svc.OutboxPublishHandler(t), ["outbox.dispatch"] = svc.OutboxDispatchHandler(t) };
        for (var i = 0; i < 12; i++) { await q.RunNextAsync(handlers); now = now.AddHours(1); }
        Assert.Single(await q.DeadLettersAsync());
        await using var db = f.Factory.Create(t);
        Assert.True(await db.CostCentres.AnyAsync(c => c.Code == "X"));
        Assert.Equal(1, await db.WebhookEvents.CountAsync(e => e.EventId == "e1"));
    }

    [Fact]
    public async Task LH132_T1_create_and_terminate_T2_cost_centre_round_trip()
    {
        var (f, t, svc, link) = await Linked(); await using var _ = f;
        var org = new OrganizationService(f.Factory, t);
        var cc = await org.AddCostCentreAsync("HQ", "المقر", "HQ");
        var q = new JobQueue(f.Factory, t, () => DateTime.UtcNow.AddMinutes(1));
        var handlers = new Dictionary<string, Func<LedgerHub.Domain.Workflow.Job, Task>> { ["webhook.process"] = svc.ProcessHandler(t) };
        async Task Send(string id, string type, object data)
        {
            var b = Body(id, type, data);
            Assert.Equal(WebhookOutcome.Accepted, await svc.ReceiveAsync(link.KeyId, link.ApiKey, Sign.Hmac(link.SigningSecret, b), b));
            for (var i = 0; i < 3; i++) await q.RunNextAsync(handlers); // the cost centre publish queued an outbox job too
        }
        await Send("a", "employee.upsert", new { externalId = "ph-7", code = "P7", nameAr = "سارة", nameEn = "Sara", hireDate = "2026-02-01", basicSalary = 8000m, costCentreCode = "HQ" });
        await Send("b", "employee.terminate", new { externalId = "ph-7", date = "2026-11-30" });
        await using (var db = f.Factory.Create(t))
        {
            var e = await db.Employees.FirstAsync(x => x.ExternalId == "ph-7");
            Assert.True(e.ReadOnly); Assert.Equal(new DateOnly(2026, 11, 30), e.TerminationDate);
            Assert.Equal(cc.Id, (await db.EmployeeAssignments.FirstAsync(a => a.EmployeeId == e.Id)).CostCentreId);
        }
        await Assert.ThrowsAsync<DomainRuleException>(async () =>
        { await using var db = f.Factory.Create(t); await f.Emp(t).AssignAsync((await db.Employees.FirstAsync()).Id, cc.Id, new DateOnly(2026, 3, 1)); });
        var ev = await svc.PublishCostCentreAsync(t, cc.Id);
        Assert.Equal(Sign.Hmac(link.SigningSecret, ev.Payload), ev.Signature);
        Assert.Contains("\"HQ\"", ev.Payload);
    }

    [Fact]
    public async Task LH136_T1_rotate_invalidates_old_key_T2_counts_correct()
    {
        var (f, t, svc, link) = await Linked(); await using var _ = f;
        var b = Body("e1", "costcentre.upsert", new { code = "X", nameAr = "س", nameEn = "X" });
        await svc.ReceiveAsync(link.KeyId, link.ApiKey, Sign.Hmac(link.SigningSecret, b), b);
        var bad = Body("e2", "boom", new { });
        await svc.ReceiveAsync(link.KeyId, link.ApiKey, Sign.Hmac(link.SigningSecret, bad), bad);
        var now = DateTime.UtcNow.AddMinutes(1);
        var q = new JobQueue(f.Factory, t, () => now);
        var h = new Dictionary<string, Func<LedgerHub.Domain.Workflow.Job, Task>> { ["webhook.process"] = svc.ProcessHandler(t) };
        for (var i = 0; i < 12; i++) { await q.RunNextAsync(h); now = now.AddHours(1); }
        var st = await svc.StatusAsync(t);
        Assert.True(st.linked); Assert.NotNull(st.lastEventUtc); Assert.Equal(1, st.deadLetters); Assert.Equal(2, st.events);
        var fresh = await svc.RotateKeyAsync(t);
        var b3 = Body("e3", "costcentre.upsert", new { code = "Y", nameAr = "ص", nameEn = "Y" });
        Assert.Equal(WebhookOutcome.Unauthorized, await svc.ReceiveAsync(link.KeyId, link.ApiKey, Sign.Hmac(link.SigningSecret, b3), b3));
        Assert.Equal(WebhookOutcome.Accepted, await svc.ReceiveAsync(fresh.KeyId, fresh.ApiKey, Sign.Hmac(fresh.SigningSecret, b3), b3));
    }
}
