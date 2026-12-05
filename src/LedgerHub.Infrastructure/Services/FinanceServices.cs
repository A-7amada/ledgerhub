using LedgerHub.Domain.Audit;
using LedgerHub.Domain.Ledger;
using LedgerHub.Domain.Master;
using LedgerHub.Domain.Workflow;
using Microsoft.EntityFrameworkCore;
using LedgerHub.Infrastructure.Persistence;

namespace LedgerHub.Infrastructure.Services;

public record PostingLine(string AccountCode, decimal Debit, decimal Credit, Guid? CostCentreId = null, Guid? ProjectId = null);

public static class Money
{
    public static decimal Round(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
}

/// <summary>LH-030 posting and LH-031 periods.</summary>
public class LedgerService : TenantService
{
    private readonly Func<DateTime> _now;
    public LedgerService(TenantDbFactory f, Guid t, Guid? u = null, Func<DateTime>? now = null) : base(f, t, u)
        => _now = now ?? (() => DateTime.UtcNow);

    /// <summary>Balanced entries only, open period, active posting accounts. Posted journals are never edited.</summary>
    public async Task<Journal> PostAsync(DateOnly date, string description, IEnumerable<PostingLine> lines,
        string? sourceType = null, Guid? sourceId = null, Guid? reverses = null)
    {
        var ls = lines.ToList();
        if (ls.Count < 2) throw new DomainRuleException("A journal needs at least two lines.");
        if (ls.Any(l => l.Debit < 0 || l.Credit < 0 || (l.Debit > 0 && l.Credit > 0) || (l.Debit == 0 && l.Credit == 0)))
            throw new DomainRuleException("Each line must have either a debit or a credit amount.");
        if (ls.Sum(l => l.Debit) != ls.Sum(l => l.Credit))
            throw new DomainRuleException($"Journal does not balance: debits {ls.Sum(l => l.Debit):0.00}, credits {ls.Sum(l => l.Credit):0.00}.");
        await using var db = Db();
        var p = await db.FiscalPeriods.FirstOrDefaultAsync(x => x.Year == date.Year && x.Month == date.Month);
        if (p == null) { p = new FiscalPeriod { TenantId = TenantId, Year = date.Year, Month = date.Month }; db.FiscalPeriods.Add(p); }
        if (p.IsClosed) throw new DomainRuleException($"Period {date.Year}-{date.Month:00} is closed.");
        var accounts = await db.Accounts.ToDictionaryAsync(a => a.Code);
        foreach (var l in ls)
        {
            if (!accounts.TryGetValue(l.AccountCode, out var a)) throw new DomainRuleException($"Account '{l.AccountCode}' not found.");
            if (!a.IsPosting) throw new DomainRuleException($"Account '{l.AccountCode}' is a group account.");
            if (!a.IsActive) throw new DomainRuleException($"Account '{l.AccountCode}' is inactive.");
        }
        // LH-101: when budget blocking is switched on, a cost centre that would pass its budget stops the posting.
        foreach (var l in ls.Where(x => x.CostCentreId.HasValue && x.Debit > 0))
            await new BudgetService(F, TenantId, UserId).EnsureWithinAsync(l.CostCentreId!.Value, date, l.Debit);
        var next = (await db.Journals.MaxAsync(j => (long?)j.Number) ?? 0) + 1;
        var j = new Journal { TenantId = TenantId, Number = next, Date = date, Description = description, SourceType = sourceType,
            SourceId = sourceId, ReversesJournalId = reverses, PostedUtc = _now() };
        db.Journals.Add(j);
        foreach (var l in ls)
            db.JournalLines.Add(new JournalLine { TenantId = TenantId, JournalId = j.Id, AccountId = accounts[l.AccountCode].Id,
                CostCentreId = l.CostCentreId, ProjectId = l.ProjectId, Debit = l.Debit, Credit = l.Credit });
        await db.SaveChangesAsync();
        return j;
    }

    /// <summary>Mirror entry. A journal can be reversed once.</summary>
    public async Task<Journal> ReverseAsync(Guid journalId, DateOnly? date = null, string? reason = null)
    {
        await using var db = Db();
        var orig = await db.Journals.AsNoTracking().FirstAsync(x => x.Id == journalId);
        if (await db.Journals.AnyAsync(x => x.ReversesJournalId == journalId)) throw new DomainRuleException("This journal is already reversed.");
        var lines = await (from l in db.JournalLines.AsNoTracking() where l.JournalId == journalId
                           join a in db.Accounts on l.AccountId equals a.Id
                           select new PostingLine(a.Code, l.Credit, l.Debit, l.CostCentreId)).ToListAsync();
        return await PostAsync(date ?? orig.Date, $"Reversal of #{orig.Number}" + (reason != null ? $": {reason}" : ""), lines,
            orig.SourceType, orig.SourceId, journalId);
    }

    public async Task ClosePeriodAsync(int year, int month)
    {
        await using var db = Db();
        var p = await db.FiscalPeriods.FirstOrDefaultAsync(x => x.Year == year && x.Month == month);
        if (p == null) { p = new FiscalPeriod { TenantId = TenantId, Year = year, Month = month }; db.FiscalPeriods.Add(p); }
        p.IsClosed = true;
        await db.SaveChangesAsync();
        // LH-141: tell PeopleHub the period is closed; the worker signs and stores it. Unlinked companies queue nothing.
        await Outbox.QueueAsync(F, TenantId, "period.closed", new { year, month });
    }

    /// <summary>Reopening needs the periods.reopen permission and is audited with a reason.</summary>
    public async Task ReopenPeriodAsync(int year, int month, Guid userId, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainRuleException("A reason is required to reopen a period.");
        await using var db = Db();
        var allowed = await (from u in db.Users where u.Id == userId
                             join rp in db.RolePermissions on u.RoleId equals (Guid?)rp.RoleId
                             where rp.Permission == Domain.Identity.Permissions.PeriodsReopen select rp.Id).AnyAsync();
        if (!allowed) throw new DomainRuleException("You do not have permission to reopen periods.");
        var p = await db.FiscalPeriods.FirstAsync(x => x.Year == year && x.Month == month);
        p.IsClosed = false;
        db.AuditEntries.Add(new AuditEntry { TenantId = TenantId, UserId = userId, Action = "period.reopen", Entity = "FiscalPeriod",
            EntityId = p.Id.ToString(), After = System.Text.Json.JsonSerializer.Serialize(new { year, month, reason }) });
        await db.SaveChangesAsync();
    }
}

public record InvoiceLineInput(string Description, decimal Quantity, decimal UnitPrice, decimal DiscountPct, decimal TaxRate);

/// <summary>LH-032 sales invoices, LH-035 receipts.</summary>
public class SalesService : TenantService
{
    private readonly LedgerService _gl;
    private readonly ApprovalService _approvals;
    public SalesService(TenantDbFactory f, Guid t, Guid? u = null, Func<DateTime>? now = null) : base(f, t, u)
    { _gl = new LedgerService(f, t, u, now); _approvals = new ApprovalService(f, t, u, now); }

    public static (decimal net, decimal tax) LineTotals(InvoiceLineInput l)
    {
        var net = Money.Round(l.Quantity * l.UnitPrice * (1 - l.DiscountPct / 100m));
        return (net, Money.Round(net * l.TaxRate));
    }

    public async Task<SalesInvoice> CreateDraftAsync(Guid customerId, DateOnly date, IEnumerable<InvoiceLineInput> lines, string currency = "EGP", Guid? projectId = null)
    {
        var rate = await new CurrencyService(F, TenantId, UserId).RateOnAsync(currency, date); // blocks when missing
        await using var db = Db();
        var inv = new SalesInvoice { TenantId = TenantId, CustomerId = customerId, Date = date, CurrencyCode = currency, Rate = rate, ProjectId = projectId };
        inv.Number = "INV-" + ((await db.SalesInvoices.CountAsync()) + 1).ToString("D5");
        db.SalesInvoices.Add(inv);
        foreach (var l in lines)
        {
            var (net, tax) = LineTotals(l);
            db.SalesInvoiceLines.Add(new SalesInvoiceLine { TenantId = TenantId, InvoiceId = inv.Id, Description = l.Description, Quantity = l.Quantity,
                UnitPrice = l.UnitPrice, DiscountPct = l.DiscountPct, TaxRate = l.TaxRate, Net = net, TaxAmount = tax });
            inv.Net += net; inv.Tax += tax;
        }
        inv.Total = inv.Net + inv.Tax;
        await db.SaveChangesAsync();
        return inv;
    }

    /// <summary>Posts the invoice, or routes it to approval when a chain applies for the 'sales_invoice' document type.</summary>
    public async Task<SalesInvoice> SubmitAsync(Guid invoiceId, Guid requesterId)
    {
        await using var db = Db();
        var inv = await db.SalesInvoices.FirstAsync(x => x.Id == invoiceId);
        if (inv.Status != "Draft") throw new DomainRuleException("Only draft invoices can be submitted.");
        var req = await _approvals.SubmitAsync("sales_invoice", inv.Id, inv.Total * inv.Rate, requesterId);
        if (req != null) { inv.Status = "PendingApproval"; inv.ApprovalRequestId = req.Id; await db.SaveChangesAsync(); return inv; }
        await PostInternal(db, inv);
        return inv;
    }

    public async Task<SalesInvoice> PostApprovedAsync(Guid invoiceId)
    {
        await using var db = Db();
        var inv = await db.SalesInvoices.FirstAsync(x => x.Id == invoiceId);
        var st = await db.ApprovalRequests.Where(r => r.Id == inv.ApprovalRequestId).Select(r => r.Status).FirstOrDefaultAsync();
        if (inv.Status != "PendingApproval" || st != ApprovalStatus.Approved) throw new DomainRuleException("The invoice is not approved.");
        await PostInternal(db, inv);
        return inv;
    }

    private async Task PostInternal(AppDbContext db, SalesInvoice inv)
    {
        var lines = new List<PostingLine>
        {
            new("1100", Money.Round(inv.Total * inv.Rate), 0),
            new("4000", 0, Money.Round(inv.Net * inv.Rate)),
        };
        var vat = Money.Round(inv.Total * inv.Rate) - Money.Round(inv.Net * inv.Rate);
        if (vat > 0) lines.Add(new PostingLine("2200", 0, vat));
        var j = await _gl.PostAsync(inv.Date, $"Sales invoice {inv.Number}", lines, "sales_invoice", inv.Id);
        inv.JournalId = j.Id; inv.Status = "Posted";
        await db.SaveChangesAsync();
    }

    /// <summary>Credit note: reverses the invoice journal. Allocated receipts must be unallocated first.</summary>
    public async Task<Journal> CreditNoteAsync(Guid invoiceId, string reason)
    {
        await using var db = Db();
        var inv = await db.SalesInvoices.FirstAsync(x => x.Id == invoiceId);
        if (inv.Status != "Posted" || inv.JournalId == null) throw new DomainRuleException("Only posted invoices can be credited.");
        if (await db.ReceiptAllocations.AnyAsync(a => a.InvoiceId == invoiceId)) throw new DomainRuleException("Unallocate receipts from this invoice first.");
        var j = await _gl.ReverseAsync(inv.JournalId.Value, null, reason);
        inv.Status = "Credited";
        await db.SaveChangesAsync();
        return j;
    }

    public async Task<decimal> OutstandingAsync(Guid invoiceId)
    {
        await using var db = Db();
        var inv = await db.SalesInvoices.AsNoTracking().FirstAsync(x => x.Id == invoiceId);
        if (inv.Status != "Posted") return 0;
        var paid = await db.ReceiptAllocations.Where(a => a.InvoiceId == invoiceId).SumAsync(a => (decimal?)a.Amount) ?? 0;
        return Money.Round(inv.Total * inv.Rate) - paid;
    }

    public async Task<Receipt> ReceiveAsync(Guid customerId, DateOnly date, decimal amount, string cashAccount = "1000")
    {
        if (amount <= 0) throw new DomainRuleException("Receipt amount must be positive.");
        var j = await _gl.PostAsync(date, "Customer receipt", new[] { new PostingLine(cashAccount, amount, 0), new PostingLine("1100", 0, amount) }, "receipt");
        await using var db = Db();
        var r = new Receipt { TenantId = TenantId, CustomerId = customerId, Date = date, Amount = amount, JournalId = j.Id };
        db.Receipts.Add(r);
        await db.SaveChangesAsync();
        return r;
    }

    public async Task<decimal> UnallocatedAsync(Guid receiptId)
    {
        await using var db = Db();
        var r = await db.Receipts.AsNoTracking().FirstAsync(x => x.Id == receiptId);
        return r.Amount - (await db.ReceiptAllocations.Where(a => a.ReceiptId == receiptId).SumAsync(a => (decimal?)a.Amount) ?? 0);
    }

    public async Task<ReceiptAllocation> AllocateAsync(Guid receiptId, Guid invoiceId, decimal amount)
    {
        if (amount <= 0) throw new DomainRuleException("Allocation must be positive.");
        if (amount > await UnallocatedAsync(receiptId)) throw new DomainRuleException("Allocation exceeds the receipt's unallocated balance.");
        if (amount > await OutstandingAsync(invoiceId)) throw new DomainRuleException("Allocation exceeds the invoice's outstanding amount.");
        await using var db = Db();
        var a = new ReceiptAllocation { TenantId = TenantId, ReceiptId = receiptId, InvoiceId = invoiceId, Amount = amount };
        db.ReceiptAllocations.Add(a);
        await db.SaveChangesAsync();
        return a;
    }

    public async Task UnallocateAsync(Guid allocationId)
    {
        await using var db = Db();
        db.ReceiptAllocations.Remove(await db.ReceiptAllocations.FirstAsync(x => x.Id == allocationId));
        await db.SaveChangesAsync();
    }
}

public record BillResult(SupplierBill Bill, string? Warning);

/// <summary>LH-033 supplier bills, LH-036 payments and cheques.</summary>
public class PurchasesService : TenantService
{
    private readonly LedgerService _gl;
    public PurchasesService(TenantDbFactory f, Guid t, Guid? u = null, Func<DateTime>? now = null) : base(f, t, u)
        => _gl = new LedgerService(f, t, u, now);

    public async Task<BillResult> RecordBillAsync(Guid supplierId, string supplierInvoiceNo, DateOnly date, decimal net, decimal vatRate, decimal withholdingRate)
    {
        var vat = Money.Round(net * vatRate);
        var wh = Money.Round(net * withholdingRate);
        var payable = net + vat - wh;
        var lines = new List<PostingLine> { new("5100", net, 0) };
        if (vat > 0) lines.Add(new PostingLine("1200", vat, 0));
        lines.Add(new PostingLine("2000", 0, payable));
        if (wh > 0) lines.Add(new PostingLine("2300", 0, wh));
        await using var db = Db();
        string? warn = await db.SupplierBills.AnyAsync(b => b.SupplierId == supplierId && b.SupplierInvoiceNo == supplierInvoiceNo)
            ? "A bill with this supplier invoice number already exists for this supplier." : null;
        var bill = new SupplierBill { TenantId = TenantId, SupplierId = supplierId, SupplierInvoiceNo = supplierInvoiceNo, Date = date, Net = net, Vat = vat, Withholding = wh, Payable = payable };
        var j = await _gl.PostAsync(date, $"Supplier bill {supplierInvoiceNo}", lines, "supplier_bill", bill.Id);
        bill.JournalId = j.Id;
        db.SupplierBills.Add(bill);
        await db.SaveChangesAsync();
        return new BillResult(bill, warn);
    }

    public async Task<decimal> BillOutstandingAsync(Guid billId)
    {
        await using var db = Db();
        var b = await db.SupplierBills.AsNoTracking().FirstAsync(x => x.Id == billId);
        return b.Payable - (await db.PaymentAllocations.Where(a => a.BillId == billId).SumAsync(a => (decimal?)a.Amount) ?? 0);
    }

    /// <summary>Cash payment posts Dr AP, Cr cash. A cheque posts Dr AP, Cr cheques payable until it clears.</summary>
    public async Task<SupplierPayment> PayAsync(Guid supplierId, DateOnly date, Guid billId, decimal amount, string method = "Cash", string? chequeNo = null)
    {
        if (amount <= 0) throw new DomainRuleException("Payment must be positive.");
        if (amount > await BillOutstandingAsync(billId)) throw new DomainRuleException("Payment exceeds the bill's outstanding amount.");
        var credit = method == "Cheque" ? "2400" : "1000";
        var j = await _gl.PostAsync(date, $"Supplier payment ({method})", new[] { new PostingLine("2000", amount, 0), new PostingLine(credit, 0, amount) }, "supplier_payment");
        await using var db = Db();
        var p = new SupplierPayment { TenantId = TenantId, SupplierId = supplierId, Date = date, Amount = amount, Method = method, ChequeNo = chequeNo,
            ChequeState = method == "Cheque" ? "Issued" : null, JournalId = j.Id };
        db.SupplierPayments.Add(p);
        db.PaymentAllocations.Add(new PaymentAllocation { TenantId = TenantId, PaymentId = p.Id, BillId = billId, Amount = amount });
        await db.SaveChangesAsync();
        return p;
    }

    private static readonly Dictionary<string, string[]> Allowed = new()
    {
        ["Issued"] = new[] { "Deposited" }, ["Deposited"] = new[] { "Cleared", "Bounced" }, ["Cleared"] = Array.Empty<string>(), ["Bounced"] = Array.Empty<string>()
    };

    public async Task ChequeAsync(Guid paymentId, string newState, DateOnly date)
    {
        await using var db = Db();
        var p = await db.SupplierPayments.FirstAsync(x => x.Id == paymentId);
        if (p.ChequeState == null) throw new DomainRuleException("This payment is not a cheque.");
        if (!Allowed[p.ChequeState].Contains(newState)) throw new DomainRuleException($"A cheque cannot go from {p.ChequeState} to {newState}.");
        if (newState == "Cleared")
            await _gl.PostAsync(date, $"Cheque {p.ChequeNo} cleared", new[] { new PostingLine("2400", p.Amount, 0), new PostingLine("1010", 0, p.Amount) }, "cheque_clear", p.Id);
        if (newState == "Bounced")
        {
            await _gl.ReverseAsync(p.JournalId, date, $"cheque {p.ChequeNo} bounced"); // AP reopens
            db.PaymentAllocations.RemoveRange(await db.PaymentAllocations.Where(a => a.PaymentId == p.Id).ToListAsync());
        }
        p.ChequeState = newState;
        await db.SaveChangesAsync();
    }
}

public record StatementImport(int Imported, int Skipped);
public record ReportRow(string Code, string Name, decimal Debit, decimal Credit, decimal Balance);

/// <summary>LH-037 bank reconciliation.</summary>
public class BankService : TenantService
{
    public BankService(TenantDbFactory f, Guid t, Guid? u = null) : base(f, t, u) { }

    public async Task<BankAccount> AddAccountAsync(string name, string accountCode = "1010")
    {
        await using var db = Db();
        var b = new BankAccount { TenantId = TenantId, Name = name, AccountCode = accountCode };
        db.BankAccounts.Add(b);
        await db.SaveChangesAsync();
        return b;
    }

    /// <summary>CSV lines: date(yyyy-MM-dd),amount,reference. Bad lines are skipped and counted.</summary>
    public async Task<StatementImport> ImportCsvAsync(Guid bankId, string csv)
    {
        int ok = 0, bad = 0;
        await using var db = Db();
        foreach (var raw in csv.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var p = raw.Trim().Split(',');
            if (p.Length >= 2 && DateOnly.TryParseExact(p[0].Trim(), "yyyy-MM-dd", out var d)
                && decimal.TryParse(p[1].Trim(), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var amt))
            { db.BankStatementLines.Add(new BankStatementLine { TenantId = TenantId, BankAccountId = bankId, Date = d, Amount = amt, Reference = p.Length > 2 ? p[2].Trim() : "" }); ok++; }
            else if (!raw.Trim().StartsWith("date", StringComparison.OrdinalIgnoreCase)) bad++;
        }
        await db.SaveChangesAsync();
        return new StatementImport(ok, bad);
    }

    /// <summary>Match unmatched statement lines to ledger lines on the bank's GL account: same amount, within 3 days.</summary>
    public async Task<int> AutoMatchAsync(Guid bankId)
    {
        await using var db = Db();
        var bank = await db.BankAccounts.AsNoTracking().FirstAsync(x => x.Id == bankId);
        var accId = await db.Accounts.Where(a => a.Code == bank.AccountCode).Select(a => a.Id).FirstAsync();
        var ledger = await (from l in db.JournalLines.AsNoTracking() where l.AccountId == accId
                            join j in db.Journals on l.JournalId equals j.Id
                            select new { l.Id, Amount = l.Debit - l.Credit, j.Date }).ToListAsync();
        var taken = await db.BankStatementLines.Where(s => s.MatchedJournalLineId != null).Select(s => s.MatchedJournalLineId!.Value).ToListAsync();
        var used = new HashSet<Guid>(taken);
        int n = 0;
        foreach (var s in await db.BankStatementLines.Where(x => x.BankAccountId == bankId && x.MatchedJournalLineId == null).OrderBy(x => x.Date).ToListAsync())
        {
            var m = ledger.Where(l => !used.Contains(l.Id) && l.Amount == s.Amount && Math.Abs(l.Date.DayNumber - s.Date.DayNumber) <= 3)
                .OrderBy(l => Math.Abs(l.Date.DayNumber - s.Date.DayNumber)).FirstOrDefault();
            if (m == null) continue;
            s.MatchedJournalLineId = m.Id; used.Add(m.Id); n++;
        }
        await db.SaveChangesAsync();
        return n;
    }

    public async Task ManualMatchAsync(Guid statementLineId, Guid journalLineId)
    {
        await using var db = Db();
        var s = await db.BankStatementLines.FirstAsync(x => x.Id == statementLineId);
        if (s.Reconciled) throw new DomainRuleException("This statement line is reconciled and locked.");
        s.MatchedJournalLineId = journalLineId;
        await db.SaveChangesAsync();
    }

    public async Task<List<BankStatementLine>> UnmatchedAsync(Guid bankId)
    {
        await using var db = Db();
        return await db.BankStatementLines.AsNoTracking().Where(x => x.BankAccountId == bankId && x.MatchedJournalLineId == null).ToListAsync();
    }

    /// <summary>Marks matched lines as reconciled. Reconciled lines cannot change.</summary>
    public async Task<int> ReconcileAsync(Guid bankId)
    {
        await using var db = Db();
        var ls = await db.BankStatementLines.Where(x => x.BankAccountId == bankId && x.MatchedJournalLineId != null && !x.Reconciled).ToListAsync();
        foreach (var l in ls) l.Reconciled = true;
        await db.SaveChangesAsync();
        return ls.Count;
    }

    public async Task UpdateLineAsync(Guid statementLineId, decimal amount)
    {
        await using var db = Db();
        var s = await db.BankStatementLines.FirstAsync(x => x.Id == statementLineId);
        if (s.Reconciled) throw new DomainRuleException("This statement line is reconciled and locked.");
        s.Amount = amount;
        await db.SaveChangesAsync();
    }
}

public record AgeingRow(Guid PartyId, decimal Current, decimal D31_60, decimal D61_90, decimal Over90)
{ public decimal Total => Current + D31_60 + D61_90 + Over90; }

/// <summary>LH-034 reports. All figures come from the ledger, in base currency.</summary>
public class ReportService : TenantService
{
    public ReportService(TenantDbFactory f, Guid t, Guid? u = null) : base(f, t, u) { }

    public async Task<List<ReportRow>> TrialBalanceAsync(DateOnly start, DateOnly end, Guid? costCentreId = null)
    {
        await using var db = Db();
        var q = from l in db.JournalLines.AsNoTracking()
                join j in db.Journals on l.JournalId equals j.Id
                join a in db.Accounts on l.AccountId equals a.Id
                where j.Date >= start && j.Date <= end && (costCentreId == null || l.CostCentreId == costCentreId)
                select new { a.Code, a.NameEn, l.Debit, l.Credit };
        return (await q.ToListAsync()).GroupBy(x => (x.Code, x.NameEn)).OrderBy(g => g.Key.Code)
            .Select(g => new ReportRow(g.Key.Code, g.Key.NameEn, g.Sum(x => x.Debit), g.Sum(x => x.Credit), g.Sum(x => x.Debit - x.Credit))).ToList();
    }

    public async Task<List<(DateOnly Date, long Number, string Description, decimal Debit, decimal Credit)>> GeneralLedgerAsync(string accountCode, DateOnly start, DateOnly end)
    {
        await using var db = Db();
        var rows = await (from l in db.JournalLines.AsNoTracking()
                          join j in db.Journals on l.JournalId equals j.Id
                          join a in db.Accounts on l.AccountId equals a.Id
                          where a.Code == accountCode && j.Date >= start && j.Date <= end
                          orderby j.Date, j.Number
                          select new { j.Date, j.Number, j.Description, l.Debit, l.Credit }).ToListAsync();
        return rows.Select(r => (r.Date, r.Number, r.Description, r.Debit, r.Credit)).ToList();
    }

    public async Task<(decimal revenue, decimal expenses, decimal netIncome)> IncomeStatementAsync(DateOnly start, DateOnly end, Guid? costCentreId = null)
    {
        await using var db = Db();
        var rows = await (from l in db.JournalLines.AsNoTracking()
                          join j in db.Journals on l.JournalId equals j.Id
                          join a in db.Accounts on l.AccountId equals a.Id
                          where j.Date >= start && j.Date <= end && (costCentreId == null || l.CostCentreId == costCentreId)
                          select new { a.Type, l.Debit, l.Credit }).ToListAsync();
        var rev = rows.Where(r => r.Type == "Revenue").Sum(r => r.Credit - r.Debit);
        var exp = rows.Where(r => r.Type == "Expense").Sum(r => r.Debit - r.Credit);
        return (rev, exp, rev - exp);
    }

    /// <summary>Assets = liabilities + equity + current-period earnings, as of a date.</summary>
    public async Task<(decimal assets, decimal liabilities, decimal equity, decimal earnings)> BalanceSheetAsync(DateOnly asOf)
    {
        await using var db = Db();
        var rows = await (from l in db.JournalLines.AsNoTracking()
                          join j in db.Journals on l.JournalId equals j.Id
                          join a in db.Accounts on l.AccountId equals a.Id
                          where j.Date <= asOf select new { a.Type, l.Debit, l.Credit }).ToListAsync();
        decimal Sum(string t, bool debitNormal) => rows.Where(r => r.Type == t).Sum(r => debitNormal ? r.Debit - r.Credit : r.Credit - r.Debit);
        return (Sum("Asset", true), Sum("Liability", false), Sum("Equity", false), Sum("Revenue", false) - Sum("Expense", true));
    }

    public async Task<List<AgeingRow>> AgeingAsync(DateOnly asOf, bool customers)
    {
        await using var db = Db();
        var items = new List<(Guid party, DateOnly date, decimal open)>();
        if (customers)
            foreach (var i in await db.SalesInvoices.AsNoTracking().Where(x => x.Status == "Posted" && x.Date <= asOf).ToListAsync())
            {
                var paid = await db.ReceiptAllocations.Where(a => a.InvoiceId == i.Id).SumAsync(a => (decimal?)a.Amount) ?? 0;
                items.Add((i.CustomerId, i.Date, Money.Round(i.Total * i.Rate) - paid));
            }
        else
            foreach (var b in await db.SupplierBills.AsNoTracking().Where(x => x.Date <= asOf).ToListAsync())
            {
                var paid = await db.PaymentAllocations.Where(a => a.BillId == b.Id).SumAsync(a => (decimal?)a.Amount) ?? 0;
                items.Add((b.SupplierId, b.Date, b.Payable - paid));
            }
        return items.Where(i => i.open != 0).GroupBy(i => i.party).Select(g =>
        {
            decimal B(int lo, int hi) => g.Where(x => { var age = asOf.DayNumber - x.date.DayNumber; return age >= lo && age <= hi; }).Sum(x => x.open);
            return new AgeingRow(g.Key, B(0, 30), B(31, 60), B(61, 90), B(91, int.MaxValue));
        }).ToList();
    }

    /// <summary>CSV export (opens in Excel). Native xlsx and PDF are tracked as open work in STATUS.md.</summary>
    public static string ToCsv(IEnumerable<ReportRow> rows) =>
        "code,name,debit,credit,balance\n" + string.Join("\n", rows.Select(r =>
            $"{r.Code},\"{r.Name.Replace("\"", "\"\"")}\",{r.Debit:0.00},{r.Credit:0.00},{r.Balance:0.00}"));
}
