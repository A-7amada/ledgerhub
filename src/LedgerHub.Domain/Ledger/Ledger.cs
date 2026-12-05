using LedgerHub.Domain.Common;

namespace LedgerHub.Domain.Ledger;

public class FiscalPeriod : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public bool IsClosed { get; set; }
}

/// <summary>Posted journals are immutable. The app role has no UPDATE or DELETE on this table.</summary>
public class Journal : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public long Number { get; set; }
    public DateOnly Date { get; set; }
    public string Description { get; set; } = "";
    public string? SourceType { get; set; }
    public Guid? SourceId { get; set; }
    public Guid? ReversesJournalId { get; set; }
    public DateTime PostedUtc { get; set; }
}

public class JournalLine : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid JournalId { get; set; }
    public Guid AccountId { get; set; }
    public Guid? CostCentreId { get; set; }
    /// <summary>LH-097: the project the line belongs to, when the cost was split onto one.</summary>
    public Guid? ProjectId { get; set; }
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
}

public class SalesInvoice : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Number { get; set; } = "";
    public Guid CustomerId { get; set; }
    public DateOnly Date { get; set; }
    public string CurrencyCode { get; set; } = "EGP";
    public decimal Rate { get; set; } = 1m;
    public decimal Net { get; set; }
    public decimal Tax { get; set; }
    public decimal Total { get; set; }
    public string Status { get; set; } = "Draft"; // Draft, PendingApproval, Posted, Credited
    public Guid? JournalId { get; set; }
    public Guid? ApprovalRequestId { get; set; }
    /// <summary>LH-098: the project the invoice belongs to, so its revenue lands on that project's margin.</summary>
    public Guid? ProjectId { get; set; }
}

public class SalesInvoiceLine : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid InvoiceId { get; set; }
    public string Description { get; set; } = "";
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal DiscountPct { get; set; }
    public decimal TaxRate { get; set; }
    public decimal Net { get; set; }
    public decimal TaxAmount { get; set; }
}

public class Receipt : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid CustomerId { get; set; }
    public DateOnly Date { get; set; }
    public decimal Amount { get; set; }
    public Guid JournalId { get; set; }
}

public class ReceiptAllocation : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid ReceiptId { get; set; }
    public Guid InvoiceId { get; set; }
    public decimal Amount { get; set; }
}

public class SupplierBill : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid SupplierId { get; set; }
    public string SupplierInvoiceNo { get; set; } = "";
    public DateOnly Date { get; set; }
    public decimal Net { get; set; }
    public decimal Vat { get; set; }
    public decimal Withholding { get; set; }
    /// <summary>Net + VAT - withholding: what we owe the supplier.</summary>
    public decimal Payable { get; set; }
    public string MatchStatus { get; set; } = "NotApplicable"; // three-way match applies once purchasing exists
    public Guid JournalId { get; set; }
}

public class SupplierPayment : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid SupplierId { get; set; }
    public DateOnly Date { get; set; }
    public decimal Amount { get; set; }
    public string Method { get; set; } = "Cash"; // Cash or Cheque
    public string? ChequeNo { get; set; }
    public string? ChequeState { get; set; }   // Issued, Deposited, Cleared, Bounced
    public Guid JournalId { get; set; }
}

public class PaymentAllocation : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid PaymentId { get; set; }
    public Guid BillId { get; set; }
    public decimal Amount { get; set; }
}

public class BankAccount : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Name { get; set; } = "";
    public string AccountCode { get; set; } = "1010";
}

public class BankStatementLine : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid BankAccountId { get; set; }
    public DateOnly Date { get; set; }
    /// <summary>Positive = money in, negative = money out.</summary>
    public decimal Amount { get; set; }
    public string Reference { get; set; } = "";
    public Guid? MatchedJournalLineId { get; set; }
    public bool Reconciled { get; set; }
}
