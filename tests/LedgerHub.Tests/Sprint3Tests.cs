using LedgerHub.Domain.Ledger;
using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace LedgerHub.Tests;

public class GlTests
{
    static readonly DateOnly D = new(2026, 12, 10);

    [Fact]
    public async Task LH030_T1_unbalanced_rejected()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        var gl = new LedgerService(f.Factory, t);
        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => gl.PostAsync(D, "x", new[] { new PostingLine("1000", 100, 0), new PostingLine("4000", 0, 99.99m) }));
        Assert.Contains("balance", ex.Message);
    }

    [Fact]
    public async Task LH030_T2_posted_journal_immutable_and_reversal_mirrors()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        var gl = new LedgerService(f.Factory, t);
        var j = await gl.PostAsync(D, "sale", new[] { new PostingLine("1000", 100, 0), new PostingLine("4000", 0, 100) });
        await using (var db = f.Factory.Create(t))
        {
            // The app role has no UPDATE or DELETE on posted journals.
            j = await db.Journals.FirstAsync();
            j.Description = "edited";
            await Assert.ThrowsAnyAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
        var rev = await gl.ReverseAsync(j.Id);
        await using var db2 = f.Factory.Create(t);
        var lines = await db2.JournalLines.Where(l => l.JournalId == rev.Id).ToListAsync();
        Assert.Equal(100, lines.Sum(l => l.Debit)); Assert.Equal(100, lines.Sum(l => l.Credit));
        Assert.Equal(j.Id, rev.ReversesJournalId);
        await Assert.ThrowsAsync<DomainRuleException>(() => gl.ReverseAsync(j.Id));
    }

    [Fact]
    public async Task LH030_T3_inactive_or_group_account_rejected()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        await using (var db = f.Factory.Create(t)) { (await db.Accounts.FirstAsync(a => a.Code == "5000")).IsActive = false; await db.SaveChangesAsync(); }
        var gl = new LedgerService(f.Factory, t);
        await Assert.ThrowsAsync<DomainRuleException>(() => gl.PostAsync(D, "x", new[] { new PostingLine("5000", 5, 0), new PostingLine("1000", 0, 5) }));
        await Assert.ThrowsAsync<DomainRuleException>(() => gl.PostAsync(D, "x", new[] { new PostingLine("1", 5, 0), new PostingLine("1000", 0, 5) }));
    }

    [Fact]
    public async Task LH031_T1_closed_period_blocks_T2_reopen_audited_and_permissioned()
    {
        await using var f = new S2Fixture(); var (t, admin, _) = await f.Company();
        var viewerRole = await f.Role(t, "Clerk"); var clerk = await f.User(t, "clerk", viewerRole);
        var gl = new LedgerService(f.Factory, t);
        await gl.ClosePeriodAsync(2026, 12);
        await Assert.ThrowsAsync<DomainRuleException>(() => gl.PostAsync(D, "x", new[] { new PostingLine("1000", 5, 0), new PostingLine("4000", 0, 5) }));
        await Assert.ThrowsAsync<DomainRuleException>(() => gl.ReopenPeriodAsync(2026, 12, clerk, "need"));
        await Assert.ThrowsAsync<DomainRuleException>(() => gl.ReopenPeriodAsync(2026, 12, admin, ""));
        await gl.ReopenPeriodAsync(2026, 12, admin, "late invoice");
        await gl.PostAsync(D, "x", new[] { new PostingLine("1000", 5, 0), new PostingLine("4000", 0, 5) });
        await using var db = f.Factory.Create(t);
        Assert.True(await db.AuditEntries.AnyAsync(a => a.Action == "period.reopen"));
    }
}

public class SalesTests
{
    static readonly DateOnly D = new(2026, 12, 10);

    static async Task<(S2Fixture f, Guid t, Guid admin, Guid cust)> Setup()
    {
        var f = new S2Fixture(); var (t, admin, _) = await f.Company();
        var p = await new PartyService(f.Factory, t).AddAsync("Customer", "C1", "Cust", "123456789", 0, 30);
        return (f, t, admin, p.Party.Id);
    }

    [Fact]
    public void LH032_T1_T2_totals_mixed_rates_and_rounding()
    {
        var a = SalesService.LineTotals(new InvoiceLineInput("a", 3, 10.005m, 0, 0.14m));   // net 30.015 -> 30.02
        Assert.Equal(30.02m, a.net); Assert.Equal(4.20m, a.tax);                             // 4.2028 -> 4.20
        var b = SalesService.LineTotals(new InvoiceLineInput("b", 1, 0.05m, 0, 0.10m));      // tax 0.005 -> 0.01 (away from zero)
        Assert.Equal(0.01m, b.tax);
        var c = SalesService.LineTotals(new InvoiceLineInput("c", 2, 100m, 10, 0m));
        Assert.Equal(180m, c.net); Assert.Equal(0m, c.tax);
    }

    [Fact]
    public async Task LH032_T3_posting_balanced_and_T4_credit_note_reverses()
    {
        var (f, t, admin, cust) = await Setup(); await using var _ = f;
        var s = new SalesService(f.Factory, t);
        var inv = await s.CreateDraftAsync(cust, D, new[] { new InvoiceLineInput("a", 2, 100, 0, 0.14m), new InvoiceLineInput("b", 1, 50, 0, 0m) });
        Assert.Equal(250m, inv.Net); Assert.Equal(28m, inv.Tax); Assert.Equal(278m, inv.Total);
        inv = await s.SubmitAsync(inv.Id, admin);
        Assert.Equal("Posted", inv.Status);
        var rep = new ReportService(f.Factory, t);
        var tb = await rep.TrialBalanceAsync(D, D);
        Assert.Equal(tb.Sum(r => r.Debit), tb.Sum(r => r.Credit));
        Assert.Equal(278m, tb.First(r => r.Code == "1100").Debit);
        Assert.Equal(28m, tb.First(r => r.Code == "2200").Credit);
        await s.CreditNoteAsync(inv.Id, "returned");
        var after = await rep.TrialBalanceAsync(D, D);
        Assert.All(after, r => Assert.Equal(0m, r.Balance));
    }

    [Fact]
    public async Task LH032_approval_over_threshold_holds_posting_until_approved()
    {
        var (f, t, admin, cust) = await Setup(); await using var _ = f;
        var mgr = await f.Role(t, "Manager"); var m = await f.User(t, "m", mgr);
        await new ApprovalService(f.Factory, t).AddChainAsync("sales_invoice", 1000, null, (1, mgr, null));
        var s = new SalesService(f.Factory, t);
        var small = await s.SubmitAsync((await s.CreateDraftAsync(cust, D, new[] { new InvoiceLineInput("a", 1, 500, 0, 0) })).Id, admin);
        Assert.Equal("Posted", small.Status);
        var big = await s.SubmitAsync((await s.CreateDraftAsync(cust, D, new[] { new InvoiceLineInput("a", 1, 5000, 0, 0) })).Id, admin);
        Assert.Equal("PendingApproval", big.Status);
        await Assert.ThrowsAsync<DomainRuleException>(() => s.PostApprovedAsync(big.Id));
        await new ApprovalService(f.Factory, t).ApproveAsync(big.ApprovalRequestId!.Value, m);
        Assert.Equal("Posted", (await s.PostApprovedAsync(big.Id)).Status);
    }

    [Fact]
    public async Task LH026_foreign_invoice_without_rate_is_blocked_and_with_rate_posts_base_amounts()
    {
        var (f, t, admin, cust) = await Setup(); await using var _ = f;
        var s = new SalesService(f.Factory, t);
        await Assert.ThrowsAsync<DomainRuleException>(() => s.CreateDraftAsync(cust, D, new[] { new InvoiceLineInput("a", 1, 100, 0, 0) }, "USD"));
        await new CurrencyService(f.Factory, t).SetRateAsync("USD", D, 50m);
        var inv = await s.SubmitAsync((await s.CreateDraftAsync(cust, D, new[] { new InvoiceLineInput("a", 1, 100, 0, 0) }, "USD")).Id, admin);
        Assert.Equal(50m, inv.Rate);
        Assert.Equal(5000m, (await new ReportService(f.Factory, t).TrialBalanceAsync(D, D)).First(r => r.Code == "1100").Debit);
    }

    [Fact]
    public async Task LH035_T1_partial_T2_overpayment_credit_T3_unallocate()
    {
        var (f, t, admin, cust) = await Setup(); await using var _ = f;
        var s = new SalesService(f.Factory, t);
        var inv = await s.SubmitAsync((await s.CreateDraftAsync(cust, D, new[] { new InvoiceLineInput("a", 1, 100, 0, 0) })).Id, admin);
        var r1 = await s.ReceiveAsync(cust, D, 40m);
        var al = await s.AllocateAsync(r1.Id, inv.Id, 40m);
        Assert.Equal(60m, await s.OutstandingAsync(inv.Id));
        var r2 = await s.ReceiveAsync(cust, D, 100m);
        await Assert.ThrowsAsync<DomainRuleException>(() => s.AllocateAsync(r2.Id, inv.Id, 61m));
        await s.AllocateAsync(r2.Id, inv.Id, 60m);
        Assert.Equal(0m, await s.OutstandingAsync(inv.Id));
        Assert.Equal(40m, await s.UnallocatedAsync(r2.Id)); // over-payment kept as credit
        await s.UnallocateAsync(al.Id);
        Assert.Equal(40m, await s.OutstandingAsync(inv.Id));
        Assert.Equal(40m, await s.UnallocatedAsync(r1.Id));
    }
}

public class PurchasesTests
{
    static readonly DateOnly D = new(2026, 12, 10);

    [Fact]
    public async Task LH033_T1_posting_T2_withholding_T3_duplicate_warns()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        var sup = (await new PartyService(f.Factory, t).AddAsync("Supplier", "S1", "Sup", "987654321", 0, 30)).Party.Id;
        var p = new PurchasesService(f.Factory, t);
        var r = await p.RecordBillAsync(sup, "B-1", D, 1000m, 0.14m, 0.01m);
        Assert.Null(r.Warning);
        Assert.Equal(10m, r.Bill.Withholding); Assert.Equal(1130m, r.Bill.Payable);
        var tb = await new ReportService(f.Factory, t).TrialBalanceAsync(D, D);
        Assert.Equal(tb.Sum(x => x.Debit), tb.Sum(x => x.Credit));
        Assert.Equal(140m, tb.First(x => x.Code == "1200").Debit);
        Assert.Equal(10m, tb.First(x => x.Code == "2300").Credit);
        Assert.Equal(1130m, tb.First(x => x.Code == "2000").Credit);
        Assert.NotNull((await p.RecordBillAsync(sup, "B-1", D, 10m, 0, 0)).Warning);
    }

    [Fact]
    public async Task LH036_T1_cheque_lifecycle_T2_bounce_reopens_bill()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        var sup = (await new PartyService(f.Factory, t).AddAsync("Supplier", "S1", "Sup", null, 0, 0)).Party.Id;
        var p = new PurchasesService(f.Factory, t);
        var bill = (await p.RecordBillAsync(sup, "B-1", D, 100m, 0, 0)).Bill;
        var pay = await p.PayAsync(sup, D, bill.Id, 100m, "Cheque", "CH-1");
        Assert.Equal(0m, await p.BillOutstandingAsync(bill.Id));
        await Assert.ThrowsAsync<DomainRuleException>(() => p.ChequeAsync(pay.Id, "Cleared", D)); // must be deposited first
        await p.ChequeAsync(pay.Id, "Deposited", D);
        await p.ChequeAsync(pay.Id, "Cleared", D);
        await Assert.ThrowsAsync<DomainRuleException>(() => p.ChequeAsync(pay.Id, "Bounced", D));

        var bill2 = (await p.RecordBillAsync(sup, "B-2", D, 50m, 0, 0)).Bill;
        var pay2 = await p.PayAsync(sup, D, bill2.Id, 50m, "Cheque", "CH-2");
        await p.ChequeAsync(pay2.Id, "Deposited", D);
        await p.ChequeAsync(pay2.Id, "Bounced", D);
        Assert.Equal(50m, await p.BillOutstandingAsync(bill2.Id));
    }
}

public class BankTests
{
    static readonly DateOnly D = new(2026, 12, 10);

    [Fact]
    public async Task LH037_T1_automatch_T2_unmatched_T3_locked()
    {
        await using var f = new S2Fixture(); var (t, _, _) = await f.Company();
        var gl = new LedgerService(f.Factory, t);
        await gl.PostAsync(D, "dep", new[] { new PostingLine("1010", 500, 0), new PostingLine("4000", 0, 500) });
        await gl.PostAsync(D, "fee", new[] { new PostingLine("5100", 20, 0), new PostingLine("1010", 0, 20) });
        var b = new BankService(f.Factory, t);
        var acc = await b.AddAccountAsync("Main");
        var imp = await b.ImportCsvAsync(acc.Id, "date,amount,ref\n2026-12-11,500.00,DEP1\n2026-12-12,-20.00,FEE\n2026-12-12,-77.00,UNKNOWN\nbad line\n");
        Assert.Equal(3, imp.Imported); Assert.Equal(1, imp.Skipped);
        Assert.Equal(2, await b.AutoMatchAsync(acc.Id));
        var un = await b.UnmatchedAsync(acc.Id);
        Assert.Single(un); Assert.Equal(-77m, un[0].Amount);
        Assert.Equal(2, await b.ReconcileAsync(acc.Id));
        await using var db = f.Factory.Create(t);
        var locked = await db.BankStatementLines.FirstAsync(x => x.Reconciled);
        await Assert.ThrowsAsync<DomainRuleException>(() => b.UpdateLineAsync(locked.Id, 1m));
    }
}

public class ReportTests
{
    static readonly DateOnly D = new(2026, 12, 10);

    [Fact]
    public async Task LH034_T1_tb_T2_balance_sheet_balances_and_cost_centre_filter_csv()
    {
        await using var f = new S2Fixture(); var (t, admin, _) = await f.Company();
        var cc = await new OrganizationService(f.Factory, t).AddCostCentreAsync("CC1", "م", "CC");
        var gl = new LedgerService(f.Factory, t);
        await gl.PostAsync(D, "capital", new[] { new PostingLine("1000", 1000, 0), new PostingLine("3000", 0, 1000) });
        await gl.PostAsync(D, "sale", new[] { new PostingLine("1000", 300, 0), new PostingLine("4000", 0, 300, cc.Id) });
        await gl.PostAsync(D, "cost", new[] { new PostingLine("5100", 120, 0, cc.Id), new PostingLine("1000", 0, 120) });
        var r = new ReportService(f.Factory, t);
        var tb = await r.TrialBalanceAsync(D, D);
        Assert.Equal(tb.Sum(x => x.Debit), tb.Sum(x => x.Credit));
        var (a, l, e, earn) = await r.BalanceSheetAsync(D);
        Assert.Equal(a, l + e + earn);
        Assert.Equal(180m, earn);
        Assert.Equal((300m, 120m, 180m), await r.IncomeStatementAsync(D, D, cc.Id));
        Assert.Equal(300m, (await r.TrialBalanceAsync(D, D, cc.Id)).First(x => x.Code == "4000").Credit);
        Assert.Equal(3, (await r.GeneralLedgerAsync("1000", D, D)).Count);
        Assert.StartsWith("code,name,debit,credit,balance", ReportService.ToCsv(tb));
    }

    [Fact]
    public async Task LH034_T3_ageing_buckets()
    {
        await using var f = new S2Fixture(); var (t, admin, _) = await f.Company();
        var cust = (await new PartyService(f.Factory, t).AddAsync("Customer", "C1", "C", null, 0, 0)).Party.Id;
        var s = new SalesService(f.Factory, t);
        foreach (var (days, amt) in new[] { (10, 100m), (40, 200m), (70, 300m), (120, 400m) })
        {
            var inv = await s.CreateDraftAsync(cust, D.AddDays(-days), new[] { new InvoiceLineInput("a", 1, amt, 0, 0) });
            await s.SubmitAsync(inv.Id, admin);
        }
        var row = (await new ReportService(f.Factory, t).AgeingAsync(D, true)).Single();
        Assert.Equal((100m, 200m, 300m, 400m), (row.Current, row.D31_60, row.D61_90, row.Over90));
        Assert.Equal(1000m, row.Total);
    }
}
