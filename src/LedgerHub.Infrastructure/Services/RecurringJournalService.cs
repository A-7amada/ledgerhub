using LedgerHub.Domain.Audit;
using LedgerHub.Domain.Finance;
using LedgerHub.Domain.Master;
using LedgerHub.Domain.Notify;
using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Services;

public record RecurringLineInput(string AccountCode, decimal Debit, decimal Credit, Guid? CostCentreId = null);

public record RecurringTemplate(RecurringJournal Template, List<RecurringJournalLine> Lines);

public record RecurringRunResult(int Generated, int Skipped, string? SkippedPeriod);

/// <summary>LH-102: journal templates the job queue repeats, with a closed period stopping that template instead of skipping it silently.</summary>
public class RecurringJournalService : TenantService
{
    private readonly LedgerService _gl;
    public RecurringJournalService(TenantDbFactory f, Guid t, Guid? u = null) : base(f, t, u) { _gl = new LedgerService(f, t, u); }

    public async Task<List<RecurringTemplate>> ListAsync()
    {
        await using var db = Db();
        var templates = await db.RecurringJournals.AsNoTracking().OrderBy(t => t.Code).ToListAsync();
        var lines = await db.RecurringJournalLines.AsNoTracking().ToListAsync();
        return templates.Select(t => new RecurringTemplate(t, lines.Where(l => l.RecurringJournalId == t.Id).OrderBy(l => l.Debit).ToList())).ToList();
    }

    public async Task<RecurringJournal> AddAsync(string code, string description, int dayOfMonth, DateOnly startDate,
        DateOnly? endDate, IReadOnlyList<RecurringLineInput> lines)
    {
        code = (code ?? "").Trim(); description = (description ?? "").Trim();
        if (code.Length == 0) throw new DomainRuleException("A template code is required.");
        if (description.Length == 0) throw new DomainRuleException("A template description is required.");
        if (dayOfMonth is < 1 or > 28) throw new DomainRuleException("The day of the month must be from 1 to 28.");
        if (endDate.HasValue && endDate < startDate) throw new DomainRuleException("The end date is before the start date.");
        if (lines.Count < 2) throw new DomainRuleException("A template needs at least two lines.");
        var debits = lines.Sum(l => l.Debit); var credits = lines.Sum(l => l.Credit);
        if (debits != credits) throw new DomainRuleException($"The template does not balance: debits {debits:0.00}, credits {credits:0.00}.");
        if (lines.Any(l => l.Debit < 0 || l.Credit < 0 || (l.Debit > 0 && l.Credit > 0) || (l.Debit == 0 && l.Credit == 0)))
            throw new DomainRuleException("Each line needs either a debit or a credit amount.");
        await using var db = Db();
        if (await db.RecurringJournals.AnyAsync(t => t.Code == code))
            throw new DomainRuleException($"Template code {code} is already used in this company.");
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.IsPosting && a.IsActive).Select(a => a.Code).ToListAsync();
        foreach (var l in lines)
            if (!accounts.Contains(l.AccountCode)) throw new DomainRuleException($"Account '{l.AccountCode}' is not an active posting account.");
        var t = new RecurringJournal
        {
            TenantId = TenantId, Code = code, Description = description, DayOfMonth = dayOfMonth,
            StartDate = startDate, EndDate = endDate, IsActive = true
        };
        db.RecurringJournals.Add(t);
        foreach (var l in lines)
            db.RecurringJournalLines.Add(new RecurringJournalLine
            {
                TenantId = TenantId, RecurringJournalId = t.Id, AccountCode = l.AccountCode,
                Debit = Money.Round(l.Debit), Credit = Money.Round(l.Credit), CostCentreId = l.CostCentreId
            });
        db.AuditEntries.Add(new AuditEntry { TenantId = TenantId, Action = "recurring.created", Entity = "RecurringJournal", EntityId = t.Id.ToString(), After = System.Text.Json.JsonSerializer.Serialize(new { description }) });
        await db.SaveChangesAsync();
        return t;
    }

    public async Task DeactivateAsync(Guid id)
    {
        await using var db = Db();
        var t = await db.RecurringJournals.FirstOrDefaultAsync(x => x.Id == id) ?? throw new DomainRuleException("That template is not in the list.");
        t.IsActive = false;
        db.AuditEntries.Add(new AuditEntry { TenantId = TenantId, Action = "recurring.deactivated", Entity = "RecurringJournal", EntityId = t.Id.ToString() });
        await db.SaveChangesAsync();
    }

    /// <summary>Posts every month that is due up to the given day. A closed period stops that template at the month, with an alert.</summary>
    public async Task<RecurringRunResult> GenerateDueAsync(DateOnly today)
    {
        await using var db = Db();
        var templates = await db.RecurringJournals.Where(t => t.IsActive).ToListAsync();
        var lines = await db.RecurringJournalLines.AsNoTracking().ToListAsync();
        var generated = 0; var skipped = 0; string? skippedPeriod = null;
        foreach (var t in templates)
        {
            var mine = lines.Where(l => l.RecurringJournalId == t.Id).ToList();
            if (mine.Count < 2) continue;
            var startMonth = new DateOnly(t.StartDate.Year, t.StartDate.Month, 1);
            var cursor = t.LastGeneratedMonth.HasValue ? t.LastGeneratedMonth.Value.AddMonths(1) : startMonth;
            while (true)
            {
                var lastMonth = new DateOnly(today.Year, today.Month, 1);
                if (t.EndDate.HasValue)
                {
                    var endMonth = new DateOnly(t.EndDate.Value.Year, t.EndDate.Value.Month, 1);
                    if (endMonth < lastMonth) lastMonth = endMonth;
                }
                if (cursor > lastMonth) break;
                var days = DateTime.DaysInMonth(cursor.Year, cursor.Month);
                var date = new DateOnly(cursor.Year, cursor.Month, Math.Min(t.DayOfMonth, days));
                if (date > today && cursor == lastMonth) break;
                try
                {
                    await _gl.PostAsync(date, $"{t.Code} {t.Description}".Trim(),
                        mine.Select(l => new PostingLine(l.AccountCode, l.Debit, l.Credit, l.CostCentreId)), "recurring_journal", t.Id);
                    t.LastGeneratedMonth = cursor;
                    generated++;
                    db.AuditEntries.Add(new AuditEntry { TenantId = TenantId, Action = "recurring.generated", Entity = "RecurringJournal", EntityId = t.Id.ToString(), After = System.Text.Json.JsonSerializer.Serialize(new { period = $"{cursor:yyyy-MM}" }) });
                }
                catch (DomainRuleException ex) when (ex.Message.Contains("closed"))
                {
                    skipped++; skippedPeriod = $"{cursor:yyyy-MM}";
                    db.AuditEntries.Add(new AuditEntry { TenantId = TenantId, Action = "recurring.skipped", Entity = "RecurringJournal", EntityId = t.Id.ToString(), After = System.Text.Json.JsonSerializer.Serialize(new { period = skippedPeriod }) });
                    await AlertAsync(db, t, skippedPeriod);
                    break;
                }
                cursor = cursor.AddMonths(1);
            }
        }
        await db.SaveChangesAsync();
        return new RecurringRunResult(generated, skipped, skippedPeriod);
    }

    private async Task AlertAsync(AppDbContext db, RecurringJournal t, string period)
    {
        var adminRole = await db.Roles.AsNoTracking().Where(r => r.Name == "Admin").Select(r => (Guid?)r.Id).FirstOrDefaultAsync();
        if (adminRole == null) return;
        foreach (var userId in await db.Users.AsNoTracking().Where(u => u.RoleId == adminRole).Select(u => u.Id).ToListAsync())
            db.Notifications.Add(new Notification
            {
                TenantId = TenantId, UserId = userId, TemplateCode = "recurring.skipped",
                TitleEn = "Recurring journal skipped", TitleAr = "تم تخطي قيد دوري",
                BodyEn = $"Template {t.Code} could not post {period} because the period is closed.",
                BodyAr = $"لم يستطع القالب {t.Code} ترحيل {period} لأن الفترة مغلقة.",
                LinkUrl = "/Recurring", CreatedUtc = DateTime.UtcNow
            });
    }
}
