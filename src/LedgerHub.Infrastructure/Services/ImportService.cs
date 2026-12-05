using LedgerHub.Domain.Audit;
using LedgerHub.Domain.Master;
using LedgerHub.Domain.Platform;
using LedgerHub.Domain.Workforce;
using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Services;

public record ImportRow(int Line, string Text, string? Error);

public record ImportPreview(string Kind, int Total, int Ok, int Errors, IReadOnlyList<ImportRow> Rows)
{
    public bool CanCommit => Errors == 0 && Ok > 0;
}

/// <summary>
/// LH-084: a CSV import that shows what it will do before it does it, and can be undone inside a window.
/// The whole file is validated first, a preview writes nothing, and a commit records one batch with the rows it
/// created so a rollback can remove exactly those rows.
/// </summary>
public class ImportService : TenantService
{
    public static readonly string[] Kinds = { "customers", "suppliers", "items", "employees", "opening_balances" };
    public const string RollbackHoursKey = "import.rollback_hours";

    public ImportService(TenantDbFactory f, Guid t, Guid? u = null) : base(f, t, u) { }

    private record Payload(List<Guid>? Ids, Guid? JournalId);

    private static List<(int Line, string[] Cells)> Parse(string csv)
    {
        var rows = new List<(int, string[])>();
        var lines = (csv ?? "").Replace("\r\n", "\n").Split('\n');
        var headerSkipped = false;
        for (var i = 0; i < lines.Length; i++)
        {
            var raw = lines[i].Trim();
            if (raw.Length == 0) continue;
            if (!headerSkipped) { headerSkipped = true; continue; }
            rows.Add((i + 1, raw.Split(',').Select(c => c.Trim()).ToArray()));
        }
        return rows;
    }

    private static string At(string[] c, int i) => i < c.Length ? c[i].Trim() : "";

    public async Task<ImportPreview> PreviewAsync(string kind, string csv)
    {
        if (!Kinds.Contains(kind))
            throw new DomainRuleException($"Import kind '{kind}' is not one of: {string.Join(", ", Kinds)}.");
        await using var db = Db();
        return await ValidateAsync(db, kind, csv);
    }

    private static async Task<ImportPreview> ValidateAsync(AppDbContext db, string kind, string csv)
    {
        var rows = Parse(csv);
        var results = new List<ImportRow>();
        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (line, c) in rows)
        {
            string? error = null;
            switch (kind)
            {
                case "customers":
                case "suppliers":
                {
                    var code = At(c, 0);
                    var name = At(c, 1);
                    if (code.Length == 0) error = "A code is needed.";
                    else if (name.Length == 0) error = "A name is needed.";
                    else if (!codes.Add(code)) error = $"Code '{code}' appears twice in this file.";
                    else if (await db.Parties.AnyAsync(p => p.Code == code)) error = $"Code '{code}' already exists.";
                    break;
                }
                case "items":
                {
                    var code = At(c, 0);
                    var nameEn = At(c, 1);
                    var unit = At(c, 3);
                    if (code.Length == 0) error = "A code is needed.";
                    else if (nameEn.Length == 0) error = "An English name is needed.";
                    else if (!codes.Add(code)) error = $"Code '{code}' appears twice in this file.";
                    else if (await db.Items.AnyAsync(i => i.Code == code)) error = $"Code '{code}' already exists.";
                    else if (unit.Length > 0 && !await db.Units.AnyAsync(u => u.Code == unit)) error = $"Unit '{unit}' does not exist.";
                    break;
                }
                case "employees":
                {
                    var code = At(c, 0);
                    var nameEn = At(c, 1);
                    var hire = At(c, 3);
                    var salary = At(c, 4);
                    if (code.Length == 0) error = "A code is needed.";
                    else if (nameEn.Length == 0) error = "An English name is needed.";
                    else if (!codes.Add(code)) error = $"Code '{code}' appears twice in this file.";
                    else if (await db.Employees.AnyAsync(e => e.Code == code)) error = $"Code '{code}' already exists.";
                    else if (!DateOnly.TryParse(hire, out _)) error = $"Hire date '{hire}' is not a date (yyyy-mm-dd).";
                    else if (!decimal.TryParse(salary, out _)) error = $"Salary '{salary}' is not a number.";
                    break;
                }
                case "opening_balances":
                {
                    var code = At(c, 0);
                    var debit = At(c, 1);
                    var credit = At(c, 2);
                    if (code.Length == 0) error = "An account code is needed.";
                    else if (!await db.Accounts.AnyAsync(a => a.Code == code && a.IsPosting)) error = $"Account '{code}' is not a posting account.";
                    else if (!decimal.TryParse(debit.Length == 0 ? "0" : debit, out _) || !decimal.TryParse(credit.Length == 0 ? "0" : credit, out _))
                        error = "Debit and credit must be numbers.";
                    break;
                }
            }
            results.Add(new ImportRow(line, string.Join(",", c), error));
        }
        return new ImportPreview(kind, results.Count, results.Count(r => r.Error == null), results.Count(r => r.Error != null), results);
    }

    /// <summary>Validates the whole file again, writes it, and records the batch that can undo it.</summary>
    public async Task<Guid> CommitAsync(string kind, string csv, DateOnly? openingDate = null)
    {
        await using var db = Db();
        var preview = await ValidateAsync(db, kind, csv);
        if (!preview.CanCommit)
            throw new DomainRuleException(
                $"Nothing was imported: the file has {preview.Errors} error(s) and {preview.Ok} row(s) ready.");

        var rows = Parse(csv);
        var ids = new List<Guid>();
        Guid? journalId = null;
        switch (kind)
        {
            case "customers":
            case "suppliers":
                foreach (var (_, c) in rows)
                {
                    var party = new Party
                    {
                        TenantId = TenantId, Kind = kind == "customers" ? "Customer" : "Supplier",
                        Code = At(c, 0), Name = At(c, 1)
                    };
                    db.Parties.Add(party);
                    ids.Add(party.Id);
                    if (At(c, 2).Length > 0 || At(c, 3).Length > 0)
                        db.PartyContacts.Add(new PartyContact
                        {
                            TenantId = TenantId, PartyId = party.Id, Name = At(c, 1),
                            Phone = At(c, 2).Length > 0 ? At(c, 2) : null,
                            Email = At(c, 3).Length > 0 ? At(c, 3) : null
                        });
                }
                break;
            case "items":
            {
                var units = await db.Units.ToListAsync();
                foreach (var (_, c) in rows)
                {
                    var unit = units.FirstOrDefault(u => string.Equals(u.Code, At(c, 3), StringComparison.OrdinalIgnoreCase))
                               ?? units.FirstOrDefault();
                    var item = new Item
                    {
                        TenantId = TenantId, Code = At(c, 0), NameEn = At(c, 1),
                        NameAr = At(c, 2).Length > 0 ? At(c, 2) : At(c, 1),
                        UnitId = unit?.Id ?? Guid.Empty
                    };
                    db.Items.Add(item);
                    ids.Add(item.Id);
                }
                break;
            }
            case "employees":
                foreach (var (_, c) in rows)
                {
                    var employee = new Employee
                    {
                        TenantId = TenantId, Code = At(c, 0), NameEn = At(c, 1),
                        NameAr = At(c, 2).Length > 0 ? At(c, 2) : At(c, 1),
                        HireDate = DateOnly.Parse(At(c, 3)),
                        BasicSalary = decimal.Parse(At(c, 4))
                    };
                    db.Employees.Add(employee);
                    ids.Add(employee.Id);
                }
                break;
            case "opening_balances":
            {
                var lines = new List<PostingLine>();
                foreach (var (_, c) in rows)
                    lines.Add(new PostingLine(At(c, 0),
                        At(c, 1).Length == 0 ? 0m : decimal.Parse(At(c, 1)),
                        At(c, 2).Length == 0 ? 0m : decimal.Parse(At(c, 2))));
                var journal = await new LedgerService(F, TenantId, UserId)
                    .PostAsync(openingDate ?? DateOnly.FromDateTime(DateTime.UtcNow), "Imported opening balances", lines, "import");
                journalId = journal.Id;
                break;
            }
        }
        if (kind != "opening_balances") await db.SaveChangesAsync();

        var hours = await new SubscriptionService(F).IntAsync(RollbackHoursKey, 24);
        var batch = new ImportBatch
        {
            TenantId = TenantId, Kind = kind, RowsCreated = rows.Count, UserId = UserId,
            RollbackUntilUtc = DateTime.UtcNow.AddHours(hours),
            Payload = System.Text.Json.JsonSerializer.Serialize(new Payload(ids, journalId))
        };
        db.ImportBatches.Add(batch);
        db.AuditEntries.Add(new AuditEntry
        {
            TenantId = TenantId, Action = "import.commit", Entity = "ImportBatch", EntityId = batch.Id.ToString(),
            After = System.Text.Json.JsonSerializer.Serialize(new { kind, rows = rows.Count })
        });
        await db.SaveChangesAsync();
        return batch.Id;
    }

    public async Task<List<ImportBatch>> BatchesAsync()
    {
        await using var db = Db();
        return await db.ImportBatches.AsNoTracking().OrderByDescending(b => b.CreatedUtc).Take(50).ToListAsync();
    }

    /// <summary>Removes exactly the rows this batch created, inside the window, and marks the batch rolled back.</summary>
    public async Task<int> RollbackAsync(Guid batchId, DateTime? now = null)
    {
        await using var db = Db();
        var batch = await db.ImportBatches.FirstOrDefaultAsync(b => b.Id == batchId)
                    ?? throw new DomainRuleException("That import batch does not exist.");
        if (batch.Status != "Committed")
            throw new DomainRuleException("This batch was already rolled back.");
        var at = now ?? DateTime.UtcNow;
        if (at > batch.RollbackUntilUtc)
            throw new DomainRuleException(
                $"The rollback window for this batch closed on {batch.RollbackUntilUtc:yyyy-MM-dd HH:mm} UTC.");

        var payload = System.Text.Json.JsonSerializer.Deserialize<Payload>(batch.Payload) ?? new Payload(null, null);
        var ids = payload.Ids ?? new List<Guid>();
        var removed = 0;
        switch (batch.Kind)
        {
            case "customers":
            case "suppliers":
            {
                var parties = await db.Parties.Where(p => ids.Contains(p.Id)).ToListAsync();
                var contacts = await db.PartyContacts.Where(c => ids.Contains(c.PartyId)).ToListAsync();
                db.PartyContacts.RemoveRange(contacts);
                db.Parties.RemoveRange(parties);
                removed = parties.Count;
                break;
            }
            case "items":
            {
                var items = await db.Items.Where(i => ids.Contains(i.Id)).ToListAsync();
                db.Items.RemoveRange(items);
                removed = items.Count;
                break;
            }
            case "employees":
            {
                var employees = await db.Employees.Where(e => ids.Contains(e.Id)).ToListAsync();
                db.Employees.RemoveRange(employees);
                removed = employees.Count;
                break;
            }
            case "opening_balances":
                if (payload.JournalId is { } journalId)
                {
                    await new LedgerService(F, TenantId, UserId)
                        .ReverseAsync(journalId, null, "Imported opening balances rolled back");
                    removed = 1;
                }
                break;
        }

        batch.Status = "RolledBack";
        batch.RolledBackUtc = at;
        db.AuditEntries.Add(new AuditEntry
        {
            TenantId = TenantId, Action = "import.rollback", Entity = "ImportBatch", EntityId = batch.Id.ToString(),
            After = System.Text.Json.JsonSerializer.Serialize(new { kind = batch.Kind, removed })
        });
        await db.SaveChangesAsync();
        return removed;
    }
}
