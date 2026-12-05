using LedgerHub.Domain.Finance;
using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Services;

public record BudgetRow(string CostCentreCode, string CostCentreName, int Month, decimal? Budget, decimal Actual)
{
    public decimal Variance => (Budget ?? 0) - Actual;
}

public record BudgetReport(int Year, int WarnPercent, bool Blocking, List<BudgetRow> Rows)
{
    public decimal TotalBudget => Rows.Sum(r => r.Budget ?? 0);
    public decimal TotalActual => Rows.Sum(r => r.Actual);
    public bool IsOver(BudgetRow row) => row.Budget.HasValue && row.Actual > row.Budget.Value * WarnPercent / 100;
}

/// <summary>LH-101: budgets per cost centre per month, compared with the expense the ledger actually holds.</summary>
public class BudgetService : TenantService
{
    public const string WarnPercentKey = "budget.warn_percent";
    public const string BlockingKey = "budget.block_posting";

    public BudgetService(TenantDbFactory f, Guid t, Guid? u = null) : base(f, t, u) { }

    public async Task SetAsync(Guid costCentreId, int year, int month, decimal amount)
    {
        if (month is < 1 or > 12) throw new DomainRuleException("Choose a month from 1 to 12.");
        if (amount < 0) throw new DomainRuleException("A budget cannot be negative.");
        await using var db = Db();
        if (!await db.CostCentres.AnyAsync(c => c.Id == costCentreId)) throw new DomainRuleException("Choose a cost centre.");
        var line = await db.BudgetLines.FirstOrDefaultAsync(b => b.CostCentreId == costCentreId && b.Year == year && b.Month == month);
        if (line == null)
        {
            db.BudgetLines.Add(new BudgetLine { TenantId = TenantId, CostCentreId = costCentreId, Year = year, Month = month, Amount = Money.Round(amount) });
        }
        else line.Amount = Money.Round(amount);
        await db.SaveChangesAsync();
    }

    public async Task SetWarnPercentAsync(int percent)
    {
        if (percent is < 1 or > 1000) throw new DomainRuleException("The warning threshold must be from 1 to 1000 percent.");
        await using var db = Db();
        var s = await db.TenantSettings.FirstOrDefaultAsync(x => x.Key == WarnPercentKey);
        if (s == null) db.TenantSettings.Add(new TenantSetting { TenantId = TenantId, Key = WarnPercentKey, Value = percent.ToString() });
        else s.Value = percent.ToString();
        await db.SaveChangesAsync();
    }

    public async Task SetBlockingAsync(bool blocking)
    {
        await using var db = Db();
        var s = await db.TenantSettings.FirstOrDefaultAsync(x => x.Key == BlockingKey);
        if (s == null) db.TenantSettings.Add(new TenantSetting { TenantId = TenantId, Key = BlockingKey, Value = blocking ? "true" : "false" });
        else s.Value = blocking ? "true" : "false";
        await db.SaveChangesAsync();
    }

    public async Task<(int WarnPercent, bool Blocking)> SettingsAsync()
    {
        await using var db = Db();
        var rows = await db.TenantSettings.AsNoTracking().Where(x => x.Key == WarnPercentKey || x.Key == BlockingKey).ToListAsync();
        var warn = rows.FirstOrDefault(x => x.Key == WarnPercentKey);
        var block = rows.FirstOrDefault(x => x.Key == BlockingKey);
        var percent = warn != null && int.TryParse(warn.Value, out var p) ? p : 100;
        return (percent, block?.Value == "true");
    }

    /// <summary>Budget against the expense debits the ledger holds for each cost centre month.</summary>
    public async Task<BudgetReport> ReportAsync(int year)
    {
        var start = new DateOnly(year, 1, 1); var end = new DateOnly(year, 12, 31);
        await using var db = Db();
        var centres = await db.CostCentres.AsNoTracking().OrderBy(c => c.Code).ToListAsync();
        var budgets = await db.BudgetLines.AsNoTracking().Where(b => b.Year == year).ToListAsync();
        var lines = await (from l in db.JournalLines.AsNoTracking()
                           join j in db.Journals.AsNoTracking() on l.JournalId equals j.Id
                           join a in db.Accounts.AsNoTracking() on l.AccountId equals a.Id
                           where j.Date >= start && j.Date <= end && a.Type == "Expense" && l.CostCentreId != null
                           select new { l.CostCentreId, j.Date, l.Debit, l.Credit }).ToListAsync();
        var actuals = lines
            .GroupBy(x => (x.CostCentreId!.Value, x.Date.Month))
            .ToDictionary(g => g.Key, g => Money.Round(g.Sum(x => x.Debit - x.Credit)));
        var rows = new List<BudgetRow>();
        foreach (var c in centres)
            for (var m = 1; m <= 12; m++)
            {
                var b = budgets.FirstOrDefault(x => x.CostCentreId == c.Id && x.Month == m)?.Amount;
                actuals.TryGetValue((c.Id, m), out var actual);
                if (b == null && actual == 0) continue;
                rows.Add(new BudgetRow(c.Code, c.NameEn, m, b, actual));
            }
        var (warn, blocking) = await SettingsAsync();
        return new BudgetReport(year, warn, blocking, rows);
    }

    /// <summary>Called by the ledger when blocking is switched on: refuses a cost centre whose expense would pass its budget.</summary>
    public async Task EnsureWithinAsync(Guid costCentreId, DateOnly date, decimal extraDebit)
    {
        var (warn, blocking) = await SettingsAsync();
        if (!blocking) return;
        await using var db = Db();
        var budget = await db.BudgetLines.AsNoTracking()
            .Where(b => b.CostCentreId == costCentreId && b.Year == date.Year && b.Month == date.Month)
            .Select(b => (decimal?)b.Amount).FirstOrDefaultAsync();
        if (budget == null) return;
        var start = new DateOnly(date.Year, date.Month, 1); var end = start.AddMonths(1).AddDays(-1);
        var actual = await (from l in db.JournalLines.AsNoTracking()
                            join j in db.Journals.AsNoTracking() on l.JournalId equals j.Id
                            join a in db.Accounts.AsNoTracking() on l.AccountId equals a.Id
                            where l.CostCentreId == costCentreId && j.Date >= start && j.Date <= end && a.Type == "Expense"
                            select (decimal?)(l.Debit - l.Credit)).SumAsync() ?? 0;
        var code = await db.CostCentres.AsNoTracking().Where(c => c.Id == costCentreId).Select(c => c.Code).FirstOrDefaultAsync() ?? "";
        if (actual + extraDebit > budget.Value * warn / 100)
            throw new DomainRuleException($"Cost centre {code} would pass its {date.Year}-{date.Month:00} budget of {budget.Value:0.00}.");
    }
}
