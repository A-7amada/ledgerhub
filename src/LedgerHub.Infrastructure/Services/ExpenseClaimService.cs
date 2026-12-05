using LedgerHub.Domain.Audit;
using LedgerHub.Domain.Finance;
using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Services;

public record ClaimLineInput(string Description, string AccountCode, decimal Amount,
    string? ReceiptName = null, string? ReceiptContentType = null, byte[]? ReceiptBytes = null);

public record ExpenseClaimView(ExpenseClaim Claim, List<ExpenseClaimLine> Lines, string EmployeeName);

public record ClaimReconcileRow(string Source, string Reference, string Employee, decimal Amount, bool Matched);

/// <summary>LH-103: native expense claims. An approved claim posts the same shape as a PeopleHub expense event: expense debits against the employee payable.</summary>
public class ExpenseClaimService : TenantService
{
    public const int MaxReceiptBytes = 2 * 1024 * 1024;
    private static readonly string[] ReceiptTypes = { "image/png", "image/jpeg", "image/webp", "application/pdf" };
    private readonly LedgerService _gl;

    public ExpenseClaimService(TenantDbFactory f, Guid t, Guid? u = null) : base(f, t, u) { _gl = new LedgerService(f, t, u); }

    public async Task<List<ExpenseClaimView>> ListAsync(Guid? employeeId = null, Guid? onlySubmittedBy = null)
    {
        await using var db = Db();
        var claims = db.ExpenseClaims.AsNoTracking().AsQueryable();
        if (employeeId.HasValue) claims = claims.Where(c => c.EmployeeId == employeeId.Value);
        if (onlySubmittedBy.HasValue) claims = claims.Where(c => c.SubmittedByUserId == onlySubmittedBy.Value);
        var list = await claims.OrderByDescending(c => c.Code).ToListAsync();
        var ids = list.Select(c => c.Id).ToList();
        var lines = await db.ExpenseClaimLines.AsNoTracking().Where(l => ids.Contains(l.ExpenseClaimId)).ToListAsync();
        var employees = await db.Employees.AsNoTracking().ToDictionaryAsync(e => e.Id, e => e.NameEn);
        return list.Select(c => new ExpenseClaimView(c, lines.Where(l => l.ExpenseClaimId == c.Id).ToList(),
            employees.TryGetValue(c.EmployeeId, out var n) ? n : "")).ToList();
    }

    public async Task<ExpenseClaimView> GetAsync(Guid claimId, Guid? viewerUserId = null)
    {
        await using var db = Db();
        var c = await db.ExpenseClaims.AsNoTracking().FirstOrDefaultAsync(x => x.Id == claimId)
                ?? throw new DomainRuleException("That claim is not in the list.");
        if (viewerUserId.HasValue && c.SubmittedByUserId != viewerUserId.Value)
            throw new DomainRuleException("That claim belongs to another employee.");
        var lines = await db.ExpenseClaimLines.AsNoTracking().Where(l => l.ExpenseClaimId == c.Id).ToListAsync();
        var name = await db.Employees.AsNoTracking().Where(e => e.Id == c.EmployeeId).Select(e => e.NameEn).FirstOrDefaultAsync() ?? "";
        return new ExpenseClaimView(c, lines, name);
    }

    public async Task<ExpenseClaim> CreateDraftAsync(Guid employeeId, DateOnly claimDate, string? notes, IReadOnlyList<ClaimLineInput> lines)
    {
        if (lines.Count == 0) throw new DomainRuleException("A claim needs at least one line.");
        await using var db = Db();
        if (!await db.Employees.AnyAsync(e => e.Id == employeeId)) throw new DomainRuleException("Choose an employee.");
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.IsPosting && a.IsActive).Select(a => a.Code).ToListAsync();
        foreach (var l in lines)
        {
            if (l.Amount <= 0) throw new DomainRuleException("Every line needs an amount greater than zero.");
            if (!accounts.Contains(l.AccountCode)) throw new DomainRuleException($"Account '{l.AccountCode}' is not an active posting account.");
            if (l.ReceiptBytes != null)
            {
                if (l.ReceiptBytes.Length > MaxReceiptBytes) throw new DomainRuleException("A receipt cannot be larger than 2 MB.");
                if (l.ReceiptContentType == null || !ReceiptTypes.Contains(l.ReceiptContentType))
                    throw new DomainRuleException("A receipt must be a PNG, JPEG, WebP image or a PDF.");
            }
        }
        var next = (await db.ExpenseClaims.CountAsync()) + 1;
        var claim = new ExpenseClaim
        {
            TenantId = TenantId, Code = $"EC-{next:00000}", EmployeeId = employeeId, ClaimDate = claimDate,
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(), Status = "Draft",
            Total = Money.Round(lines.Sum(l => l.Amount))
        };
        db.ExpenseClaims.Add(claim);
        foreach (var l in lines)
            db.ExpenseClaimLines.Add(new ExpenseClaimLine
            {
                TenantId = TenantId, ExpenseClaimId = claim.Id, Description = l.Description.Trim(),
                AccountCode = l.AccountCode, Amount = Money.Round(l.Amount),
                ReceiptName = l.ReceiptName, ReceiptContentType = l.ReceiptContentType, ReceiptBytes = l.ReceiptBytes
            });
        db.AuditEntries.Add(new AuditEntry { TenantId = TenantId, Action = "claim.created", Entity = "ExpenseClaim", EntityId = claim.Id.ToString() });
        await db.SaveChangesAsync();
        return claim;
    }

    public async Task<ExpenseClaim> SubmitAsync(Guid claimId, Guid userId)
    {
        await using var db = Db();
        var c = await db.ExpenseClaims.FirstOrDefaultAsync(x => x.Id == claimId) ?? throw new DomainRuleException("That claim is not in the list.");
        if (c.Status != "Draft") throw new DomainRuleException($"Claim {c.Code} is already {c.Status.ToLowerInvariant()}.");
        c.Status = "Submitted"; c.SubmittedUtc = DateTime.UtcNow; c.SubmittedByUserId = userId;
        db.AuditEntries.Add(new AuditEntry { TenantId = TenantId, Action = "claim.submitted", Entity = "ExpenseClaim", EntityId = c.Id.ToString() });
        await db.SaveChangesAsync();
        return c;
    }

    /// <summary>Approves and posts. Nobody approves their own claim.</summary>
    public async Task<ExpenseClaim> ApproveAsync(Guid claimId, Guid userId, DateOnly? approvedOn = null)
    {
        await using var db = Db();
        var c = await db.ExpenseClaims.FirstOrDefaultAsync(x => x.Id == claimId) ?? throw new DomainRuleException("That claim is not in the list.");
        if (c.Status != "Submitted") throw new DomainRuleException($"Claim {c.Code} is {c.Status.ToLowerInvariant()}, not submitted.");
        if (c.SubmittedByUserId == userId) throw new DomainRuleException("A claim cannot be approved by the person who submitted it.");
        var lines = await db.ExpenseClaimLines.AsNoTracking().Where(l => l.ExpenseClaimId == c.Id).ToListAsync();
        if (lines.Count == 0) throw new DomainRuleException("That claim has no lines.");
        var map = await db.TenantSettings.AsNoTracking().Where(x => x.Key.StartsWith(PayrollMappingService.Prefix))
            .ToDictionaryAsync(x => x.Key.Substring(PayrollMappingService.Prefix.Length), x => x.Value);
        var payable = map.TryGetValue("expensePayable", out var m) ? m : "2100";
        var postings = lines.Select(l => new PostingLine(l.AccountCode, l.Amount, 0)).ToList();
        postings.Add(new PostingLine(payable, 0, Money.Round(lines.Sum(l => l.Amount))));
        var date = approvedOn ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var journal = await _gl.PostAsync(date, $"Expense claim {c.Code} approved", postings, "expense_claim", c.Id);
        c.Status = "Approved"; c.DecidedByUserId = userId; c.DecidedUtc = DateTime.UtcNow; c.JournalId = journal.Id;
        db.AuditEntries.Add(new AuditEntry { TenantId = TenantId, Action = "claim.approved", Entity = "ExpenseClaim", EntityId = c.Id.ToString(), After = System.Text.Json.JsonSerializer.Serialize(new { journal = journal.Number }) });
        await db.SaveChangesAsync();
        return c;
    }

    public async Task<ExpenseClaim> RejectAsync(Guid claimId, Guid userId, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainRuleException("Say why the claim is rejected.");
        await using var db = Db();
        var c = await db.ExpenseClaims.FirstOrDefaultAsync(x => x.Id == claimId) ?? throw new DomainRuleException("That claim is not in the list.");
        if (c.Status != "Submitted") throw new DomainRuleException($"Claim {c.Code} is {c.Status.ToLowerInvariant()}, not submitted.");
        if (c.SubmittedByUserId == userId) throw new DomainRuleException("A claim cannot be decided by the person who submitted it.");
        c.Status = "Rejected"; c.DecidedByUserId = userId; c.DecidedUtc = DateTime.UtcNow; c.RejectionReason = reason.Trim();
        db.AuditEntries.Add(new AuditEntry { TenantId = TenantId, Action = "claim.rejected", Entity = "ExpenseClaim", EntityId = c.Id.ToString() });
        await db.SaveChangesAsync();
        return c;
    }

    /// <summary>Native claims and PeopleHub-sourced expenses on one screen, matched by amount.</summary>
    public async Task<List<ClaimReconcileRow>> ReconcileAsync()
    {
        await using var db = Db();
        var claims = await db.ExpenseClaims.AsNoTracking().Where(c => c.Status == "Approved").ToListAsync();
        var employees = await db.Employees.AsNoTracking().ToDictionaryAsync(e => e.Id, e => e.NameEn);
        var journals = await db.Journals.AsNoTracking().Where(j => j.SourceType == "expense_claim" || j.SourceType == "peoplehub_expense").ToListAsync();
        var journalLines = await db.JournalLines.AsNoTracking()
            .Where(l => journals.Select(j => j.Id).Contains(l.JournalId)).ToListAsync();
        decimal Total(Guid journalId) => Money.Round(journalLines.Where(l => l.JournalId == journalId).Sum(l => l.Debit));
        var rows = new List<ClaimReconcileRow>();
        foreach (var c in claims)
        {
            var mine = journals.Where(j => j.Id == c.JournalId).ToList();
            var amount = mine.Count > 0 ? Total(mine[0].Id) : c.Total;
            var matched = journals.Any(j => j.SourceType == "peoplehub_expense" && Total(j.Id) == amount);
            rows.Add(new ClaimReconcileRow("native", c.Code, employees.TryGetValue(c.EmployeeId, out var n) ? n : "", amount, matched));
        }
        foreach (var j in journals.Where(j => j.SourceType == "peoplehub_expense"))
        {
            var amount = Total(j.Id);
            var matched = claims.Any(c => c.Total == amount);
            rows.Add(new ClaimReconcileRow("peoplehub", j.Description, "", amount, matched));
        }
        return rows;
    }
}
