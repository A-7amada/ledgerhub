using LedgerHub.Domain.Master;
using LedgerHub.Domain.Ledger;
using LedgerHub.Domain.Finance;
using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Services;

public record DepreciationMonth(DateOnly Month, decimal Amount);

public record RegisterRow(string CategoryCode, string CategoryName, int Assets, decimal Cost, decimal Accumulated)
{
    public decimal NetBookValue => Cost - Accumulated;
}

public record DepreciationResult(Guid? JournalId, long? JournalNumber, decimal Amount, int Assets);

/// <summary>LH-100: the asset register, straight-line depreciation and disposal. Every run posts one journal.</summary>
public class FixedAssetService : TenantService
{
    private readonly LedgerService _gl;
    public FixedAssetService(TenantDbFactory f, Guid t, Guid? u = null) : base(f, t, u) { _gl = new LedgerService(f, t, u); }

    public async Task<List<AssetCategory>> CategoriesAsync()
    {
        await using var db = Db();
        return await db.AssetCategories.AsNoTracking().OrderBy(c => c.Code).ToListAsync();
    }

    /// <summary>A category names its life, its residual and the five accounts its journals touch. Defaults are the chart template's codes.</summary>
    public async Task<AssetCategory> AddCategoryAsync(string code, string name, int lifeMonths, decimal residualPercent = 0,
        string assetAccount = "1500", string accumulatedAccount = "1590", string expenseAccount = "5150",
        string gainAccount = "4150", string lossAccount = "5250")
    {
        code = (code ?? "").Trim(); name = (name ?? "").Trim();
        if (code.Length == 0) throw new DomainRuleException("A category code is required.");
        if (name.Length == 0) throw new DomainRuleException("A category name is required.");
        if (lifeMonths <= 0) throw new DomainRuleException("The useful life must be at least one month.");
        if (lifeMonths > 600) throw new DomainRuleException("The useful life cannot be longer than 600 months.");
        if (residualPercent < 0 || residualPercent >= 100) throw new DomainRuleException("The residual percent must be from 0 up to less than 100.");
        await using var db = Db();
        if (await db.AssetCategories.AnyAsync(c => c.Code == code))
            throw new DomainRuleException($"Asset category code {code} is already used in this company.");
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.IsPosting && a.IsActive).Select(a => a.Code).ToListAsync();
        foreach (var acc in new[] { assetAccount, accumulatedAccount, expenseAccount, gainAccount, lossAccount })
            if (!accounts.Contains(acc)) throw new DomainRuleException($"Account '{acc}' is not an active posting account.");
        var c = new AssetCategory
        {
            TenantId = TenantId, Code = code, Name = name, LifeMonths = lifeMonths, ResidualPercent = residualPercent,
            AssetAccountCode = assetAccount, AccumulatedAccountCode = accumulatedAccount,
            ExpenseAccountCode = expenseAccount, GainAccountCode = gainAccount, LossAccountCode = lossAccount
        };
        db.AssetCategories.Add(c);
        await db.SaveChangesAsync();
        return c;
    }

    public async Task<List<FixedAsset>> AssetsAsync()
    {
        await using var db = Db();
        return await db.FixedAssets.AsNoTracking().OrderBy(a => a.Code).ToListAsync();
    }

    /// <summary>Acquiring an asset posts it: the category's asset account against the payable it was bought on.</summary>
    public async Task<FixedAsset> AddAssetAsync(string code, string name, Guid categoryId, decimal cost, DateOnly purchaseDate,
        string creditAccount = "2000")
    {
        code = (code ?? "").Trim(); name = (name ?? "").Trim();
        if (code.Length == 0) throw new DomainRuleException("An asset code is required.");
        if (name.Length == 0) throw new DomainRuleException("An asset name is required.");
        if (cost <= 0) throw new DomainRuleException("The asset cost must be greater than zero.");
        await using var db = Db();
        var c = await db.AssetCategories.AsNoTracking().FirstOrDefaultAsync(x => x.Id == categoryId)
                ?? throw new DomainRuleException("Choose an asset category.");
        if (await db.FixedAssets.AnyAsync(a => a.Code == code))
            throw new DomainRuleException($"Asset code {code} is already used in this company.");
        var a = new FixedAsset
        {
            TenantId = TenantId, Code = code, Name = name, CategoryId = categoryId,
            Cost = Money.Round(cost), PurchaseDate = purchaseDate, Status = "Active"
        };
        db.FixedAssets.Add(a);
        await db.SaveChangesAsync();
        await _gl.PostAsync(purchaseDate, $"Asset {code} acquired",
            new[] { new PostingLine(c.AssetAccountCode, a.Cost, 0), new PostingLine(creditAccount, 0, a.Cost) },
            "fixed_asset", a.Id);
        return a;
    }

    /// <summary>The monthly amounts for one asset, starting in the month it was purchased.</summary>
    public async Task<List<DepreciationMonth>> ScheduleAsync(Guid assetId)
    {
        await using var db = Db();
        var a = await db.FixedAssets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == assetId)
                ?? throw new DomainRuleException("That asset is not in the register.");
        var c = await db.AssetCategories.AsNoTracking().FirstAsync(x => x.Id == a.CategoryId);
        var list = new List<DepreciationMonth>();
        var start = new DateOnly(a.PurchaseDate.Year, a.PurchaseDate.Month, 1);
        for (var n = 1; n <= c.LifeMonths; n++)
            list.Add(new DepreciationMonth(start.AddMonths(n - 1), Money.Round(Cumulative(c, a.Cost, n) - Cumulative(c, a.Cost, n - 1))));
        return list;
    }

    private static decimal Depreciable(AssetCategory c, decimal cost) => Money.Round(cost * (100 - c.ResidualPercent) / 100);

    private static decimal Cumulative(AssetCategory c, decimal cost, int months)
    {
        if (months <= 0) return 0;
        var depreciable = Depreciable(c, cost);
        if (months >= c.LifeMonths) return depreciable;
        return Math.Min(depreciable, Money.Round(depreciable / c.LifeMonths * months));
    }

    private static int MonthIndex(DateOnly d) => d.Year * 12 + d.Month;

    /// <summary>Depreciates every active asset to the given month and posts one journal for the whole run.</summary>
    public async Task<DepreciationResult> DepreciateAsync(int year, int month)
    {
        if (month is < 1 or > 12) throw new DomainRuleException("Choose a month from 1 to 12.");
        var runStart = new DateOnly(year, month, 1);
        var runEnd = runStart.AddMonths(1).AddDays(-1);
        await using var db = Db();
        var cats = await db.AssetCategories.AsNoTracking().ToDictionaryAsync(c => c.Id);
        var assets = await db.FixedAssets
            .Where(a => a.Status == "Active" && a.PurchaseDate <= runEnd)
            .ToListAsync();
        var byCategory = new Dictionary<Guid, decimal>();
        var touched = new List<(FixedAsset Asset, decimal Target)>();
        foreach (var a in assets)
        {
            if (a.DepreciatedThrough.HasValue && a.DepreciatedThrough.Value >= runStart) continue;
            if (!cats.TryGetValue(a.CategoryId, out var c)) continue;
            var start = new DateOnly(a.PurchaseDate.Year, a.PurchaseDate.Month, 1);
            var monthsDue = Math.Min(c.LifeMonths, MonthIndex(runStart) - MonthIndex(start) + 1);
            if (monthsDue <= 0) continue;
            var target = Cumulative(c, a.Cost, monthsDue);
            var amount = Money.Round(target - a.AccumulatedDepreciation);
            if (amount <= 0) continue;
            byCategory[c.Id] = byCategory.TryGetValue(c.Id, out var sum) ? sum + amount : amount;
            touched.Add((a, target));
        }
        if (touched.Count == 0)
            return new DepreciationResult(null, null, 0, 0);
        var lines = new List<PostingLine>();
        foreach (var (catId, amount) in byCategory)
        {
            var c = cats[catId];
            lines.Add(new PostingLine(c.ExpenseAccountCode, Money.Round(amount), 0));
            lines.Add(new PostingLine(c.AccumulatedAccountCode, 0, Money.Round(amount)));
        }
        var journal = await _gl.PostAsync(runEnd, $"Depreciation {year}-{month:00}", lines, "depreciation");
        foreach (var (a, target) in touched)
        {
            a.AccumulatedDepreciation = target;
            a.DepreciatedThrough = runStart;
        }
        await db.SaveChangesAsync();
        return new DepreciationResult(journal.Id, journal.Number, Money.Round(byCategory.Values.Sum()), touched.Count);
    }

    /// <summary>Sells or scraps an asset: clears cost and accumulated depreciation, records the proceeds and the gain or loss.</summary>
    public async Task<Journal> DisposeAsync(Guid assetId, DateOnly date, decimal proceeds)
    {
        if (proceeds < 0) throw new DomainRuleException("The proceeds cannot be negative.");
        await using var db = Db();
        var a = await db.FixedAssets.FirstOrDefaultAsync(x => x.Id == assetId)
                ?? throw new DomainRuleException("That asset is not in the register.");
        if (a.Status != "Active") throw new DomainRuleException($"Asset {a.Code} is already disposed.");
        if (date < a.PurchaseDate) throw new DomainRuleException("The disposal date is before the purchase date.");
        var c = await db.AssetCategories.AsNoTracking().FirstAsync(x => x.Id == a.CategoryId);
        var netBookValue = Money.Round(a.Cost - a.AccumulatedDepreciation);
        proceeds = Money.Round(proceeds);
        var lines = new List<PostingLine>
        {
            new(c.AccumulatedAccountCode, Money.Round(a.AccumulatedDepreciation), 0),
            new(c.AssetAccountCode, 0, Money.Round(a.Cost))
        };
        if (proceeds > 0) lines.Add(new PostingLine("1000", proceeds, 0));
        if (proceeds > netBookValue) lines.Add(new PostingLine(c.GainAccountCode, 0, Money.Round(proceeds - netBookValue)));
        if (proceeds < netBookValue) lines.Add(new PostingLine(c.LossAccountCode, Money.Round(netBookValue - proceeds), 0));
        var journal = await _gl.PostAsync(date, $"Disposal {a.Code}", lines, "fixed_asset", a.Id);
        a.Status = "Disposed";
        a.DisposalDate = date;
        a.Proceeds = proceeds;
        a.DisposalJournalId = journal.Id;
        await db.SaveChangesAsync();
        return journal;
    }

    /// <summary>The register: active assets per category, cost against accumulated depreciation.</summary>
    public async Task<List<RegisterRow>> RegisterAsync()
    {
        await using var db = Db();
        var cats = await db.AssetCategories.AsNoTracking().OrderBy(c => c.Code).ToListAsync();
        var assets = await db.FixedAssets.AsNoTracking().Where(a => a.Status == "Active").ToListAsync();
        return cats.Select(c =>
        {
            var mine = assets.Where(a => a.CategoryId == c.Id).ToList();
            return new RegisterRow(c.Code, c.Name, mine.Count, Money.Round(mine.Sum(a => a.Cost)), Money.Round(mine.Sum(a => a.AccumulatedDepreciation)));
        }).ToList();
    }
}
