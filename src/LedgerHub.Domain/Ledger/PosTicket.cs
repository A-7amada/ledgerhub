using LedgerHub.Domain.Common;

namespace LedgerHub.Domain.Ledger;

/// <summary>
/// LH-152: a counter sale that stopped at the approval threshold. The invoice exists but is not posted, and nothing
/// was issued or collected, so the items and the warehouse are remembered here until the cashier finishes the sale.
/// </summary>
public class PosTicket : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid InvoiceId { get; set; }
    public Guid WarehouseId { get; set; }
    public string CashAccount { get; set; } = "1000";
    /// <summary>The lines as they were rung, so the stock can be issued when the sale is finished.</summary>
    public string LinesJson { get; set; } = "";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}
