using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerHub.Tests;

// LH-103
public class ExpenseClaimTests
{
    private static readonly DateOnly Day = new(2026, 12, 1);

    private static async Task<(S2Fixture f, Guid t, Guid employee, Guid submitter, Guid manager, ExpenseClaimService svc)> Setup()
    {
        var f = new S2Fixture(); var (t, admin, _) = await f.Company();
        var employee = (await new EmployeeService(f.Factory, t, new FieldCrypto(new byte[32])).AddAsync("E1", "موظف", "Employee one", null, null, new DateOnly(2025, 1, 1), 5000m)).Id;
        return (f, t, employee, admin, Guid.NewGuid(), new ExpenseClaimService(f.Factory, t));
    }

    private static byte[] Receipt() => new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 };

    [Fact]
    public async Task T1_an_approved_claim_posts_balanced_and_keeps_its_receipt()
    {
        var (f, t, employee, submitter, manager, svc) = await Setup(); await using var _ = f;
        var claim = await svc.CreateDraftAsync(employee, Day, "Trip", new[]
        {
            new ClaimLineInput("Travel", "5100", 200m, "receipt.png", "image/png", Receipt()),
            new ClaimLineInput("Meals", "5200", 100m)
        });
        Assert.Equal(300m, claim.Total);
        var submitted = await svc.SubmitAsync(claim.Id, submitter);
        Assert.Equal("Submitted", submitted.Status);
        var approved = await svc.ApproveAsync(claim.Id, manager, Day);
        Assert.Equal("Approved", approved.Status);
        Assert.NotNull(approved.JournalId);

        var tb = await new ReportService(f.Factory, t).TrialBalanceAsync(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31));
        Assert.Equal(200m, tb.Single(x => x.Code == "5100").Debit);
        Assert.Equal(100m, tb.Single(x => x.Code == "5200").Debit);
        Assert.Equal(300m, tb.Single(x => x.Code == "2100").Credit);
        await using var db = f.Factory.Create(t);
        var line = await db.ExpenseClaimLines.AsNoTracking().FirstAsync(l => l.ExpenseClaimId == claim.Id && l.ReceiptName != null);
        Assert.Equal(Receipt(), line.ReceiptBytes);
        Assert.Equal("receipt.png", line.ReceiptName);
    }

    [Fact]
    public async Task T2_nobody_approves_their_own_claim()
    {
        var (f, _, employee, submitter, manager, svc) = await Setup(); await using var _ = f;
        var claim = await svc.CreateDraftAsync(employee, Day, null, new[] { new ClaimLineInput("Travel", "5100", 50m) });
        await svc.SubmitAsync(claim.Id, submitter);
        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => svc.ApproveAsync(claim.Id, submitter, Day));
        Assert.Contains("cannot be approved", ex.Message);
        var still = await svc.GetAsync(claim.Id);
        Assert.Equal("Submitted", still.Claim.Status);
        Assert.Equal("Approved", (await svc.ApproveAsync(claim.Id, manager, Day)).Status);
    }

    [Fact]
    public async Task T3_native_and_peoplehub_claims_reconcile_on_one_screen()
    {
        var (f, t, employee, submitter, manager, svc) = await Setup(); await using var _ = f;
        var claim = await svc.CreateDraftAsync(employee, Day, null, new[] { new ClaimLineInput("Expense", "5000", 300m) });
        await svc.SubmitAsync(claim.Id, submitter);
        await svc.ApproveAsync(claim.Id, manager, Day);

        await new LedgerService(f.Factory, t).PostAsync(Day, "PeopleHub expense claim EXT-1 approved",
            new[] { new PostingLine("5000", 300m, 0), new PostingLine("2100", 0, 300m) }, "peoplehub_expense");

        var rows = await svc.ReconcileAsync();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.True(r.Matched));
        Assert.All(rows, r => Assert.Equal(300m, r.Amount));
        Assert.Contains(rows, r => r.Source == "native" && r.Reference == claim.Code);
        Assert.Contains(rows, r => r.Source == "peoplehub");

        // The same journal shape: one debit to the expense account and one credit to the employee payable.
        await using var db = f.Factory.Create(t);
        foreach (var j in await db.Journals.AsNoTracking().Where(j => j.SourceType == "expense_claim" || j.SourceType == "peoplehub_expense").ToListAsync())
        {
            var lines = await db.JournalLines.AsNoTracking().Where(l => l.JournalId == j.Id).ToListAsync();
            var accounts = await db.Accounts.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Code);
            var debit = lines.Single(l => l.Debit > 0);
            var credit = lines.Single(l => l.Credit > 0);
            Assert.Equal("5000", accounts[debit.AccountId]);
            Assert.Equal("2100", accounts[credit.AccountId]);
            Assert.Equal(debit.Debit, credit.Credit);
        }
    }

    [Fact]
    public async Task T4_an_employee_sees_only_their_own_claims_and_companies_stay_apart()
    {
        var (f, _, employee, submitter, manager, svc) = await Setup(); await using var _ = f;
        var mine = await svc.CreateDraftAsync(employee, Day, null, new[] { new ClaimLineInput("Mine", "5100", 10m) });
        var theirs = await svc.CreateDraftAsync(employee, Day, null, new[] { new ClaimLineInput("Theirs", "5100", 20m) });
        await svc.SubmitAsync(mine.Id, submitter);
        await svc.SubmitAsync(theirs.Id, manager);

        var own = await svc.ListAsync(onlySubmittedBy: submitter);
        Assert.Single(own);
        Assert.Equal(mine.Id, own[0].Claim.Id);
        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => svc.GetAsync(theirs.Id, submitter));
        Assert.Contains("another employee", ex.Message);
        Assert.Equal("Submitted", (await svc.GetAsync(theirs.Id)).Claim.Status);

        var (t2, _, _) = await f.Company("other");
        Assert.Empty(await new ExpenseClaimService(f.Factory, t2).ListAsync());
        Assert.Empty(await new ExpenseClaimService(f.Factory, t2).ReconcileAsync());
    }
}
