using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-096: projects (job orders).
public class ProjectTests
{
    [Fact]
    public async Task T1_duplicate_code_rejected()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        var svc = new ProjectService(f.Factory, t);
        await svc.AddAsync("PRJ-1", "Tower A");
        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => svc.AddAsync("PRJ-1", "Tower B"));
        Assert.Contains("already used", ex.Message);
        var (t2, _, _) = await f.Company("other");
        var p = await new ProjectService(f.Factory, t2).AddAsync("PRJ-1", "Tower C");
        Assert.Equal("PRJ-1", p.Code);
    }

    [Fact]
    public async Task T2_used_project_cannot_be_deleted()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        var svc = new ProjectService(f.Factory, t);
        var p = await svc.AddAsync("PRJ-2", "Villa 9");
        await svc.DeleteAsync(p.Id);
        Assert.Empty(await svc.ListAsync());

        var used = await svc.AddAsync("PRJ-3", "Villa 10");
        await using (var db = f.Factory.Create(t)) { (await db.Projects.FirstAsync(x => x.Id == used.Id)).IsUsed = true; await db.SaveChangesAsync(); }
        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => svc.DeleteAsync(used.Id));
        Assert.Contains("Close it instead", ex.Message);
        await svc.CloseAsync(used.Id);
        var after = (await svc.ListAsync()).Single(x => x.Id == used.Id);
        Assert.Equal("Closed", after.Status);
        Assert.True(after.IsUsed);
        await svc.ReopenAsync(used.Id);
        Assert.Equal("Open", (await svc.ListAsync()).Single(x => x.Id == used.Id).Status);
    }

    [Fact]
    public async Task T3_tenant_isolation()
    {
        await using var f = new S2Fixture(); var (a, _, _) = await f.Company("a"); var (b, _, _) = await f.Company("b");
        await new ProjectService(f.Factory, a).AddAsync("ONLY-A", "A only");
        Assert.Empty(await new ProjectService(f.Factory, b).ListAsync());
        Assert.Single(await new ProjectService(f.Factory, a).ListAsync());
        await using var db = f.Factory.Create(b);
        Assert.Empty(await db.Projects.ToListAsync());
    }
}
