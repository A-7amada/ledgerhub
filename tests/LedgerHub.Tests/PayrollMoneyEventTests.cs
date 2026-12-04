using System.Text.Json;
using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-140 approved advances, loans and expense claims post journals through the mapping.
public class PayrollMoneyEventTests
{
    private static JsonElement Data(object o)
    {
        using var d = JsonDocument.Parse(JsonSerializer.Serialize(o));
        return d.RootElement.Clone();
    }

    [Fact]
    public async Task T1_each_event_posts_a_balanced_journal_on_the_mapped_accounts()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        var svc = new EmployeeMoneyEventPoster(f.Factory, t);
        await svc.PostAsync("advance.approved", Data(new { advanceId = "ADV-1", employeeExternalId = "ph-1", amount = 1500m, currency = "EGP", approvedOn = "2026-12-04" }));
        await svc.PostAsync("loan.approved", Data(new { loanId = "LN-1", employeeExternalId = "ph-1", amount = 20000m, currency = "EGP" }));
        await svc.PostAsync("expense.approved", Data(new { claimId = "EXP-1", employeeExternalId = "ph-1", amount = 480.5m, currency = "EGP" }));
        await using var db = f.Factory.Create(t);
        var acc = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Code, a => a.Id);

        async Task Check(string source, string debitCode, decimal amount, string creditCode)
        {
            var j = await db.Journals.AsNoTracking().FirstAsync(x => x.SourceType == source);
            var lines = await db.JournalLines.AsNoTracking().Where(l => l.JournalId == j.Id).ToListAsync();
            Assert.Equal(lines.Sum(l => l.Debit), lines.Sum(l => l.Credit));
            Assert.Equal(amount, lines.Single(l => l.AccountId == acc[debitCode]).Debit);
            Assert.Equal(amount, lines.Single(l => l.AccountId == acc[creditCode]).Credit);
        }
        await Check("peoplehub_advance", "1300", 1500m, "1010");
        await Check("peoplehub_loan", "1300", 20000m, "1010");
        await Check("peoplehub_expense", "5000", 480.5m, "2100");
        Assert.Equal(3, await db.Journals.CountAsync(j => j.SourceType!.StartsWith("peoplehub_")));
    }

    [Fact]
    public async Task T2_duplicate_delivery_of_the_same_approval_is_ignored()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        var svc = new EmployeeMoneyEventPoster(f.Factory, t);
        var data = Data(new { claimId = "EXP-9", employeeExternalId = "ph-1", amount = 100m, currency = "EGP" });
        await svc.PostAsync("expense.approved", data);
        await svc.PostAsync("expense.approved", data); // same approval, new delivery
        await using var db = f.Factory.Create(t);
        Assert.Equal(1, await db.Journals.CountAsync(j => j.SourceType == "peoplehub_expense"));
    }

    [Fact]
    public async Task T3_unmapped_account_is_blocked_and_named()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        await using (var db = f.Factory.Create(t))
        {
            db.TenantSettings.Add(new LedgerHub.Domain.Finance.TenantSetting { TenantId = t, Key = "payroll.map.expense", Value = "7777" });
            await db.SaveChangesAsync();
        }
        var ex = await Assert.ThrowsAsync<DomainRuleException>(() =>
            new EmployeeMoneyEventPoster(f.Factory, t).PostAsync("expense.approved", Data(new { claimId = "EXP-7", employeeExternalId = "ph-1", amount = 50m, currency = "EGP" })));
        Assert.Contains("'expense'", ex.Message);
        Assert.Contains("7777", ex.Message);
        await using var db2 = f.Factory.Create(t);
        Assert.Equal(0, await db2.Journals.CountAsync(j => j.SourceType == "peoplehub_expense"));
    }
}
