using LedgerHub.Domain.Common;

namespace LedgerHub.Domain.Ledger;

/// <summary>LH-063: one document per sales or purchase return, with its reversal journal and the stock journal that moved the goods.</summary>
public class ReturnDocument : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Number { get; set; } = "";
    public string Kind { get; set; } = "sales";
    public Guid DocumentId { get; set; }
    public DateOnly Date { get; set; }
    public string Reason { get; set; } = "";
    public decimal Net { get; set; }
    public decimal Tax { get; set; }
    public decimal Total { get; set; }
    public Guid? JournalId { get; set; }
    public Guid? StockJournalId { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

public class ReturnLine : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid ReturnId { get; set; }
    public Guid? ItemId { get; set; }
    public Guid? WarehouseId { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal TaxRate { get; set; }
    public decimal Net { get; set; }
    public decimal Tax { get; set; }
}
