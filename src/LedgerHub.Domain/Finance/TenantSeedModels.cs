using LedgerHub.Domain.Common;

namespace LedgerHub.Domain.Finance;

public class Account : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Code { get; set; } = "";
    public string NameAr { get; set; } = "";
    public string NameEn { get; set; } = "";
    public string Type { get; set; } = ""; // Asset, Liability, Equity, Revenue, Expense
}

public class TenantSetting : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}
