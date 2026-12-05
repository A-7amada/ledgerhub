using LedgerHub.Domain.Common;

namespace LedgerHub.Domain.Finance;

/// <summary>LH-100: an asset category carries the life, the method and the accounts a depreciation run posts to.</summary>
public class AssetCategory : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Months the asset depreciates over. Configurable per category.</summary>
    public int LifeMonths { get; set; }
    /// <summary>Residual value as a percentage of cost, left undepreciated.</summary>
    public decimal ResidualPercent { get; set; }
    /// <summary>Straight-line for now; the column lets a second method arrive without a migration.</summary>
    public string Method { get; set; } = "StraightLine";
    public string AssetAccountCode { get; set; } = "1500";
    public string AccumulatedAccountCode { get; set; } = "1590";
    public string ExpenseAccountCode { get; set; } = "5150";
    public string GainAccountCode { get; set; } = "4150";
    public string LossAccountCode { get; set; } = "5250";
}

/// <summary>LH-100: one asset in the register, with the depreciation posted against it so far.</summary>
public class FixedAsset : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public Guid CategoryId { get; set; }
    public decimal Cost { get; set; }
    public DateOnly PurchaseDate { get; set; }
    /// <summary>Active or Disposed. A disposed asset leaves the register and keeps its history.</summary>
    public string Status { get; set; } = "Active";
    public decimal AccumulatedDepreciation { get; set; }
    /// <summary>First day of the last month this asset was depreciated to; null before the first run.</summary>
    public DateOnly? DepreciatedThrough { get; set; }
    public DateOnly? DisposalDate { get; set; }
    public decimal? Proceeds { get; set; }
    public Guid? DisposalJournalId { get; set; }
}

/// <summary>LH-101: one month of a cost centre's budget. Actuals come from the ledger, never from this table.</summary>
public class BudgetLine : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid CostCentreId { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public decimal Amount { get; set; }
}
