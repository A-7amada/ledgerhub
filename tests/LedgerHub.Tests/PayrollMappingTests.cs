using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using Xunit;

namespace LedgerHub.Tests;

// LH-138
public class PayrollMappingTests
{
    [Fact]
    public async Task T2_defaults_are_seeded_and_T3_changes_are_audited_with_before_and_after()
    {
        await using var f = new S2Fixture(); var (t, admin, _) = await f.Company();
        var svc = new PayrollMappingService(f.Factory, t, admin);
        await svc.EnsureDefaultsAsync(); await svc.EnsureDefaultsAsync();
        var map = await svc.GetAsync();
        Assert.Equal("5000", map["basic"]); Assert.Equal("2100", map["netPayable"]);
        await svc.SetAsync("basic", "5100");
        Assert.Equal("5100", (await svc.GetAsync())["basic"]);
        await using var db = f.Factory.Create(t);
        var a = await db.AuditEntries.FirstAsync(x => x.Action == "payroll.map.update");
        Assert.Contains("5000", a.Before); Assert.Contains("5100", a.After); Assert.Equal(admin, a.UserId);
        await Assert.ThrowsAsync<DomainRuleException>(() => svc.SetAsync("basic", "9999"));
        await Assert.ThrowsAsync<DomainRuleException>(() => svc.SetAsync("nonsense", "5100"));
    }

    [Fact]
    public async Task T1_mapped_account_that_is_missing_blocks_posting_and_names_the_component_and_mapping_is_used()
    {
        await using var f = new S2Fixture(); var (t, admin, _) = await f.Company();
        var svc = new PayrollMappingService(f.Factory, t, admin);
        await svc.SetAsync("basic", "5100");
        const string json = @"{""runId"":""r1"",""period"":""2026-12"",""calcVersion"":1,""currency"":""EGP"",""lines"":[{""component"":""basic"",""amount"":100},{""component"":""netPayable"",""amount"":100}]}";
        using (var d = JsonDocument.Parse(json)) await new PayrollEventPoster(f.Factory, t).PostAsync(d.RootElement.Clone());
        await using var db = f.Factory.Create(t);
        var acc = await db.Accounts.FirstAsync(a => a.Code == "5100");
        Assert.Equal(100m, await db.JournalLines.Where(l => l.AccountId == acc.Id).SumAsync(l => l.Debit)); // mapping honoured
        // Corrupt the mapping directly to an account that does not exist: the error names the component.
        var row = await db.TenantSettings.FirstAsync(x => x.Key == "payroll.map.basic"); row.Value = "7777"; await db.SaveChangesAsync();
        using var d2 = JsonDocument.Parse(json.Replace("r1", "r2"));
        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => new PayrollEventPoster(f.Factory, t).PostAsync(d2.RootElement.Clone()));
        Assert.Contains("'basic'", ex.Message); Assert.Contains("7777", ex.Message);
    }

    [Fact]
    public async Task T4_one_company_mapping_is_invisible_to_another()
    {
        await using var f = new S2Fixture(); var (a, adminA, _) = await f.Company("alpha"); var (b, adminB, _) = await f.Company("beta");
        await new PayrollMappingService(f.Factory, a, adminA).SetAsync("tax", "5100");
        Assert.Equal("5100", (await new PayrollMappingService(f.Factory, a).GetAsync())["tax"]);
        Assert.Equal("2120", (await new PayrollMappingService(f.Factory, b).GetAsync())["tax"]);
    }
}
