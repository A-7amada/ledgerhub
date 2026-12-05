using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-100
public class FixedAssetTests
{
    private static readonly DateOnly Start = new(2026, 1, 1);

    private static async Task<(S2Fixture f, Guid t, FixedAssetService svc, Guid cat)> Setup(int lifeMonths = 48, decimal residual = 0)
    {
        var f = new S2Fixture(); var (t, _, _) = await f.Company();
        var svc = new FixedAssetService(f.Factory, t);
        var cat = await svc.AddCategoryAsync("MACH", "Machines", lifeMonths, residual);
        return (f, t, svc, cat.Id);
    }

    private static async Task<(decimal Debit, decimal Credit)> TrialAsync(S2Fixture f, Guid t, string code)
    {
        var rows = await new ReportService(f.Factory, t).TrialBalanceAsync(new DateOnly(2026, 1, 1), new DateOnly(2029, 12, 31));
        var r = rows.FirstOrDefault(x => x.Code == code);
        return (r?.Debit ?? 0, r?.Credit ?? 0);
    }

    private static async Task<int> JournalCountAsync(S2Fixture f, Guid t)
    {
        await using var db = f.Factory.Create(t);
        return await db.Journals.CountAsync();
    }

    [Fact]
    public async Task T1_depreciation_schedule_and_the_first_month_journal()
    {
        var (f, t, svc, cat) = await Setup(); await using var _ = f;
        var a = await svc.AddAssetAsync("M1", "Machine", cat, 12000m, Start);
        var schedule = await svc.ScheduleAsync(a.Id);
        Assert.Equal(48, schedule.Count);
        Assert.All(schedule, m => Assert.Equal(250m, m.Amount));
        Assert.Equal(12000m, schedule.Sum(m => m.Amount));
        Assert.Equal(new DateOnly(2026, 1, 1), schedule[0].Month);
        Assert.Equal(new DateOnly(2029, 12, 1), schedule[^1].Month);

        var run = await svc.DepreciateAsync(2026, 1);
        Assert.Equal(250m, run.Amount);
        Assert.Equal(1, run.Assets);
        Assert.NotNull(run.JournalId);
        Assert.Equal((250m, 0m), await TrialAsync(f, t, "5150"));
        Assert.Equal((0m, 250m), await TrialAsync(f, t, "1590"));
        Assert.Equal(250m, (await svc.AssetsAsync()).Single().AccumulatedDepreciation);

        for (var i = 2; i <= 48; i++) await svc.DepreciateAsync(2026 + (i - 1) / 12, (i - 1) % 12 + 1);
        var done = (await svc.AssetsAsync()).Single();
        Assert.Equal(12000m, done.AccumulatedDepreciation);
        Assert.Equal(0m, (await svc.RegisterAsync()).Single().NetBookValue);
    }

    [Fact]
    public async Task T2_disposal_mid_life_posts_the_gain_and_the_loss()
    {
        var (f, t, svc, cat) = await Setup(); await using var _ = f;
        var a = await svc.AddAssetAsync("M1", "Machine", cat, 12000m, Start);
        for (var m = 1; m <= 12; m++) await svc.DepreciateAsync(2026, m);
        for (var m = 1; m <= 6; m++) await svc.DepreciateAsync(2027, m);
        Assert.Equal(4500m, (await svc.AssetsAsync()).Single().AccumulatedDepreciation);

        await svc.DisposeAsync(a.Id, new DateOnly(2027, 7, 15), 8000m);
        Assert.Equal((0m, 500m), await TrialAsync(f, t, "4150"));
        var (assetD, assetC) = await TrialAsync(f, t, "1500");
        Assert.Equal(assetD, assetC);
        var (accD, accC) = await TrialAsync(f, t, "1590");
        Assert.Equal(accD, accC);
        Assert.Equal(8000m, (await TrialAsync(f, t, "1000")).Debit);
        var disposed = (await svc.AssetsAsync()).Single();
        Assert.Equal("Disposed", disposed.Status);
        Assert.Equal(8000m, disposed.Proceeds);
        Assert.Empty((await svc.RegisterAsync()).Where(r => r.Assets > 0));

        var b = await svc.AddAssetAsync("M2", "Second machine", cat, 12000m, new DateOnly(2027, 1, 1));
        for (var i = 1; i <= 18; i++) await svc.DepreciateAsync(2027 + (i - 1) / 12, (i - 1) % 12 + 1);
        Assert.Equal(4500m, (await svc.AssetsAsync()).Single(x => x.Id == b.Id).AccumulatedDepreciation);
        await svc.DisposeAsync(b.Id, new DateOnly(2028, 7, 1), 7000m);
        Assert.Equal((500m, 0m), await TrialAsync(f, t, "5250"));
    }

    [Fact]
    public async Task T3_register_equals_the_ledger()
    {
        var (f, t, svc, cat) = await Setup(); await using var _ = f;
        var vehicles = await svc.AddCategoryAsync("VEH", "Vehicles", 60);
        await svc.AddAssetAsync("M1", "Machine", cat, 12000m, Start);
        await svc.AddAssetAsync("V1", "Van", vehicles.Id, 30000m, Start);
        await svc.DepreciateAsync(2026, 1);
        await svc.DepreciateAsync(2026, 2);

        var rows = await svc.RegisterAsync();
        var cost = rows.Sum(r => r.Cost);
        var accumulated = rows.Sum(r => r.Accumulated);
        Assert.Equal(42000m, cost);
        Assert.Equal(1500m, accumulated);
        var (assetD, assetC) = await TrialAsync(f, t, "1500");
        var (accD, accC) = await TrialAsync(f, t, "1590");
        Assert.Equal(cost, assetD - assetC);
        Assert.Equal(accumulated, accC - accD);
        Assert.Equal(rows.Sum(r => r.NetBookValue), (assetD - assetC) - (accC - accD));
    }

    [Fact]
    public async Task T4_the_run_is_idempotent_and_a_closed_period_is_refused()
    {
        var (f, t, svc, cat) = await Setup(); await using var _ = f;
        await svc.AddAssetAsync("M1", "Machine", cat, 12000m, Start);
        var before = await JournalCountAsync(f, t);
        Assert.Equal(250m, (await svc.DepreciateAsync(2026, 1)).Amount);
        Assert.Equal(before + 1, await JournalCountAsync(f, t));
        var again = await svc.DepreciateAsync(2026, 1);
        Assert.Equal(0m, again.Amount);
        Assert.Null(again.JournalId);
        Assert.Equal(before + 1, await JournalCountAsync(f, t));

        var mid = await svc.AddAssetAsync("M2", "Bought mid month", cat, 1200m, new DateOnly(2026, 3, 20));
        var march = await svc.DepreciateAsync(2026, 3);
        Assert.Equal(2, march.Assets);
        // January was the only month depreciated before March, so March catches February and March up: 500 for the machine plus 25 for the mid-month asset.
        Assert.Equal(525m, march.Amount);
        Assert.Equal(new DateOnly(2026, 3, 1), (await svc.AssetsAsync()).Single(x => x.Id == mid.Id).DepreciatedThrough);

        await new LedgerService(f.Factory, t).ClosePeriodAsync(2026, 5);
        await svc.AddAssetAsync("M3", "Bought before the closed month", cat, 1200m, new DateOnly(2026, 4, 2));
        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => svc.DepreciateAsync(2026, 5));
        Assert.Contains("2026-05", ex.Message);
    }

    [Fact]
    public async Task T5_tenant_isolation_and_a_category_with_its_own_life()
    {
        var (f, t, svc, cat) = await Setup(); await using var _ = f;
        var (t2, _, _) = await f.Company("other");
        var other = new FixedAssetService(f.Factory, t2);
        await svc.AddAssetAsync("M1", "Machine", cat, 12000m, Start);
        Assert.Empty(await other.AssetsAsync());
        Assert.Empty(await other.CategoriesAsync());
        await using (var db2 = f.Factory.Create(t2)) Assert.Equal(0, await db2.FixedAssets.CountAsync());

        var computers = await svc.AddCategoryAsync("IT", "Computers", 24);
        var laptop = await svc.AddAssetAsync("C1", "Laptop", computers.Id, 12000m, Start);
        var sched = await svc.ScheduleAsync(laptop.Id);
        Assert.Equal(24, sched.Count);
        Assert.All(sched, m => Assert.Equal(500m, m.Amount));
    }
}
