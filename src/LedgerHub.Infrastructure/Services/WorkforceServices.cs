using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LedgerHub.Domain.Master;
using LedgerHub.Domain.Workforce;
using LedgerHub.Domain.Workflow;
using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Services;

/// <summary>AES-256-GCM field encryption. Key comes from LEDGERHUB_DATA_KEY (base64, 32 bytes). Never stored in the database or the repo.</summary>
public sealed class FieldCrypto
{
    private readonly byte[] _key;
    public FieldCrypto(byte[] key)
    {
        if (key.Length != 32) throw new ArgumentException("Data key must be 32 bytes.");
        _key = key;
    }

    public static FieldCrypto FromEnvironment()
    {
        var v = Environment.GetEnvironmentVariable("LEDGERHUB_DATA_KEY");
        if (string.IsNullOrWhiteSpace(v)) throw new InvalidOperationException("LEDGERHUB_DATA_KEY is not set.");
        return new FieldCrypto(Convert.FromBase64String(v));
    }

    public string Encrypt(string plain)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var data = Encoding.UTF8.GetBytes(plain);
        var cipher = new byte[data.Length]; var tag = new byte[16];
        using var g = new AesGcm(_key, 16);
        g.Encrypt(nonce, data, cipher, tag);
        return Convert.ToBase64String(nonce.Concat(tag).Concat(cipher).ToArray());
    }

    public string Decrypt(string enc)
    {
        var all = Convert.FromBase64String(enc);
        var plain = new byte[all.Length - 28];
        using var g = new AesGcm(_key, 16);
        g.Decrypt(all[..12], all[28..], all[12..28], plain);
        return Encoding.UTF8.GetString(plain);
    }
}

/// <summary>LH-040 employees, contracts, assignments.</summary>
public class EmployeeService : TenantService
{
    private readonly FieldCrypto _crypto;
    private readonly PlatformService _platform;
    public EmployeeService(TenantDbFactory f, Guid t, FieldCrypto crypto, Guid? u = null) : base(f, t, u)
    { _crypto = crypto; _platform = new PlatformService(f); }

    public async Task<Employee> AddAsync(string code, string nameAr, string nameEn, string? nationalId, string? iban, DateOnly hire, decimal basic)
    {
        await using var db = Db();
        await _platform.EnsureCanAddEmployeeAsync(TenantId, await db.Employees.CountAsync(e => e.TerminationDate == null));
        var e = new Employee { TenantId = TenantId, Code = code, NameAr = nameAr, NameEn = nameEn, HireDate = hire, BasicSalary = basic,
            NationalIdEnc = nationalId == null ? null : _crypto.Encrypt(nationalId), IbanEnc = iban == null ? null : _crypto.Encrypt(iban) };
        db.Employees.Add(e);
        await db.SaveChangesAsync();
        return e;
    }

    public string? NationalId(Employee e) => e.NationalIdEnc == null ? null : _crypto.Decrypt(e.NationalIdEnc);

    /// <summary>Closes the open assignment on the day before and opens a new one. History is kept.</summary>
    public async Task AssignAsync(Guid employeeId, Guid costCentreId, DateOnly from)
    {
        await using var db = Db();
        if ((await db.Employees.AsNoTracking().FirstAsync(x => x.Id == employeeId)).ReadOnly) throw new DomainRuleException("This employee comes from PeopleHub and is read-only here.");
        foreach (var open in await db.EmployeeAssignments.Where(a => a.EmployeeId == employeeId && a.ToDate == null).ToListAsync())
            open.ToDate = from.AddDays(-1);
        db.EmployeeAssignments.Add(new EmployeeAssignment { TenantId = TenantId, EmployeeId = employeeId, CostCentreId = costCentreId, FromDate = from });
        await db.SaveChangesAsync();
    }

    public async Task<List<EmployeeAssignment>> HistoryAsync(Guid employeeId)
    {
        await using var db = Db();
        return await db.EmployeeAssignments.AsNoTracking().Where(a => a.EmployeeId == employeeId).OrderBy(a => a.FromDate).ToListAsync();
    }

    public async Task AddAllowanceAsync(Guid employeeId, string name, decimal amount)
    {
        await using var db = Db();
        db.EmployeeAllowances.Add(new EmployeeAllowance { TenantId = TenantId, EmployeeId = employeeId, Name = name, Amount = amount });
        await db.SaveChangesAsync();
    }
}

public record DayResult(bool Late, bool Early, int OvertimeMinutes, bool HasPunches);

/// <summary>LH-041 attendance. Device times are local wall-clock times stored as given.</summary>
public class AttendanceService : TenantService
{
    public AttendanceService(TenantDbFactory f, Guid t, Guid? u = null) : base(f, t, u) { }

    /// <summary>Idempotent: a punch with the same employee and time is ignored.</summary>
    public async Task<(int added, int ignored)> ImportPunchesAsync(IEnumerable<(Guid employeeId, DateTime at, string device)> punches)
    {
        int added = 0, ignored = 0;
        await using var db = Db();
        foreach (var p in punches)
        {
            var at = DateTime.SpecifyKind(p.at, DateTimeKind.Utc);
            if (await db.Punches.AnyAsync(x => x.EmployeeId == p.employeeId && x.AtUtc == at) || db.Punches.Local.Any(x => x.EmployeeId == p.employeeId && x.AtUtc == at))
            { ignored++; continue; }
            db.Punches.Add(new Punch { TenantId = TenantId, EmployeeId = p.employeeId, AtUtc = at, DeviceId = p.device });
            added++;
        }
        await db.SaveChangesAsync();
        return (added, ignored);
    }

    public async Task<Shift> AddShiftAsync(string name, TimeOnly start, TimeOnly end, int grace = 10)
    {
        await using var db = Db();
        var s = new Shift { TenantId = TenantId, Name = name, Start = start, End = end, GraceMinutes = grace };
        db.Shifts.Add(s);
        await db.SaveChangesAsync();
        return s;
    }

    public async Task<DayResult> EvaluateAsync(Guid employeeId, DateOnly day, Shift shift)
    {
        await using var db = Db();
        var from = DateTime.SpecifyKind(day.ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc); var to = from.AddDays(1);
        var ps = await db.Punches.AsNoTracking().Where(p => p.EmployeeId == employeeId && p.AtUtc >= from && p.AtUtc < to).OrderBy(p => p.AtUtc).ToListAsync();
        if (ps.Count == 0) return new DayResult(false, false, 0, false);
        var first = TimeOnly.FromDateTime(ps.First().AtUtc); var last = TimeOnly.FromDateTime(ps.Last().AtUtc);
        var late = first > shift.Start.AddMinutes(shift.GraceMinutes);
        var early = last < shift.End;
        var ot = last > shift.End ? (int)(last - shift.End).TotalMinutes : 0;
        return new DayResult(late, early, ot, true);
    }

    /// <summary>Manual entries need a reason and are applied only after a second person approves.</summary>
    public async Task<ManualAttendance> EnterManualAsync(Guid employeeId, DateOnly date, TimeOnly @in, TimeOnly @out, string reason, Guid enteredBy)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainRuleException("A reason is required for manual attendance.");
        await using var db = Db();
        var m = new ManualAttendance { TenantId = TenantId, EmployeeId = employeeId, Date = date, In = @in, Out = @out, Reason = reason, EnteredBy = enteredBy };
        db.ManualAttendances.Add(m);
        await db.SaveChangesAsync();
        return m;
    }

    public async Task ApproveManualAsync(Guid id, Guid approver)
    {
        await using var db = Db();
        var m = await db.ManualAttendances.FirstAsync(x => x.Id == id);
        if (m.Status != "Pending") throw new DomainRuleException("Already decided.");
        if (m.EnteredBy == approver) throw new DomainRuleException("You cannot approve your own manual entry.");
        m.Status = "Approved";
        foreach (var t in new[] { m.In, m.Out })
        {
            var at = DateTime.SpecifyKind(m.Date.ToDateTime(t), DateTimeKind.Utc);
            if (!await db.Punches.AnyAsync(p => p.EmployeeId == m.EmployeeId && p.AtUtc == at))
                db.Punches.Add(new Punch { TenantId = TenantId, EmployeeId = m.EmployeeId, AtUtc = at, Source = "manual" });
        }
        await db.SaveChangesAsync();
    }
}

/// <summary>LH-042 leave from a ledger.</summary>
public class LeaveService : TenantService
{
    private readonly ApprovalService _approvals;
    public LeaveService(TenantDbFactory f, Guid t, Guid? u = null) : base(f, t, u) { _approvals = new ApprovalService(f, t, u); }

    public async Task<LeaveType> AddTypeAsync(string code, string name, decimal annual, decimal carryMax)
    {
        await using var db = Db();
        var lt = new LeaveType { TenantId = TenantId, Code = code, Name = name, AnnualDays = annual, CarryOverMax = carryMax };
        db.LeaveTypes.Add(lt);
        await db.SaveChangesAsync();
        return lt;
    }

    public async Task AccrueAsync(Guid employeeId, Guid typeId, int year)
    {
        await using var db = Db();
        var lt = await db.LeaveTypes.AsNoTracking().FirstAsync(x => x.Id == typeId);
        db.LeaveLedger.Add(new LeaveLedgerEntry { TenantId = TenantId, EmployeeId = employeeId, LeaveTypeId = typeId, Year = year, Days = lt.AnnualDays, Kind = "Accrual" });
        await db.SaveChangesAsync();
    }

    public async Task AdjustAsync(Guid employeeId, Guid typeId, int year, decimal days, string note)
    {
        await using var db = Db();
        db.LeaveLedger.Add(new LeaveLedgerEntry { TenantId = TenantId, EmployeeId = employeeId, LeaveTypeId = typeId, Year = year, Days = days, Kind = "Adjustment", Note = note });
        await db.SaveChangesAsync();
    }

    public async Task<decimal> BalanceAsync(Guid employeeId, Guid typeId)
    {
        await using var db = Db();
        return await db.LeaveLedger.Where(l => l.EmployeeId == employeeId && l.LeaveTypeId == typeId).SumAsync(l => (decimal?)l.Days) ?? 0;
    }

    /// <summary>Year end: balance above the type's carry-over maximum expires.</summary>
    public async Task CarryOverAsync(Guid employeeId, Guid typeId, int endingYear)
    {
        await using var db = Db();
        var lt = await db.LeaveTypes.AsNoTracking().FirstAsync(x => x.Id == typeId);
        var bal = await BalanceAsync(employeeId, typeId);
        if (bal > lt.CarryOverMax)
        {
            db.LeaveLedger.Add(new LeaveLedgerEntry { TenantId = TenantId, EmployeeId = employeeId, LeaveTypeId = typeId, Year = endingYear, Days = lt.CarryOverMax - bal, Kind = "Expire" });
            await db.SaveChangesAsync();
        }
    }

    public async Task<LeaveRequest> RequestAsync(Guid employeeId, Guid typeId, DateOnly from, DateOnly to, Guid requesterId)
    {
        var days = to.DayNumber - from.DayNumber + 1;
        if (days <= 0) throw new DomainRuleException("The end date is before the start date.");
        var bal = await BalanceAsync(employeeId, typeId);
        if (days > bal) throw new DomainRuleException($"Insufficient leave balance: requested {days}, available {bal}.");
        await using var db = Db();
        var r = new LeaveRequest { TenantId = TenantId, EmployeeId = employeeId, LeaveTypeId = typeId, From = from, To = to, Days = days };
        db.LeaveRequests.Add(r);
        var ar = await _approvals.SubmitAsync("leave", r.Id, days, requesterId);
        if (ar != null) r.ApprovalRequestId = ar.Id; else await ApplyAsync(db, r);
        await db.SaveChangesAsync();
        return r;
    }

    public async Task FinalizeAsync(Guid requestId)
    {
        await using var db = Db();
        var r = await db.LeaveRequests.FirstAsync(x => x.Id == requestId);
        var st = await db.ApprovalRequests.Where(a => a.Id == r.ApprovalRequestId).Select(a => a.Status).FirstOrDefaultAsync();
        if (r.Status == "Pending" && st == ApprovalStatus.Approved) { await ApplyAsync(db, r); await db.SaveChangesAsync(); }
        else if (r.Status == "Pending" && st == ApprovalStatus.Rejected) { r.Status = "Rejected"; await db.SaveChangesAsync(); }
        else if (r.Status == "Pending") throw new DomainRuleException("The leave request is not approved yet.");
    }

    private Task ApplyAsync(AppDbContext db, LeaveRequest r)
    {
        r.Status = "Approved";
        db.LeaveLedger.Add(new LeaveLedgerEntry { TenantId = TenantId, EmployeeId = r.EmployeeId, LeaveTypeId = r.LeaveTypeId, Year = r.From.Year, Days = -r.Days, Kind = "Use" });
        return Task.CompletedTask;
    }
}

/// <summary>LH-046 loans and advances.</summary>
public class LoanService : TenantService
{
    public LoanService(TenantDbFactory f, Guid t, Guid? u = null) : base(f, t, u) { }

    public async Task<Loan> CreateAsync(Guid employeeId, decimal principal, int instalments, int startYear, int startMonth)
    {
        if (principal <= 0 || instalments <= 0) throw new DomainRuleException("Principal and instalments must be positive.");
        await using var db = Db();
        var loan = new Loan { TenantId = TenantId, EmployeeId = employeeId, Principal = principal };
        db.Loans.Add(loan);
        var each = Money.Round(principal / instalments); var left = principal;
        for (var i = 1; i <= instalments; i++)
        {
            var amt = i == instalments ? left : each; left -= amt;
            var d = new DateOnly(startYear, startMonth, 1).AddMonths(i - 1);
            db.LoanInstalments.Add(new LoanInstalment { TenantId = TenantId, LoanId = loan.Id, Seq = i, Year = d.Year, Month = d.Month, Amount = amt });
        }
        await db.SaveChangesAsync();
        return loan;
    }

    public async Task<List<LoanInstalment>> ScheduleAsync(Guid loanId)
    {
        await using var db = Db();
        return await db.LoanInstalments.AsNoTracking().Where(i => i.LoanId == loanId).OrderBy(i => i.Seq).ToListAsync();
    }

    /// <summary>Cancels unpaid instalments and returns the amount the employee settles in one go.</summary>
    public async Task<decimal> SettleEarlyAsync(Guid loanId)
    {
        await using var db = Db();
        var due = await db.LoanInstalments.Where(i => i.LoanId == loanId && i.Status == "Due").ToListAsync();
        foreach (var i in due) i.Status = "Settled";
        (await db.Loans.FirstAsync(l => l.Id == loanId)).Settled = true;
        await db.SaveChangesAsync();
        return due.Sum(i => i.Amount);
    }
}

public record PayrollSettings(decimal InsuranceEmployeeRate, decimal InsuranceEmployerRate, decimal InsurableMin, decimal InsurableMax,
    decimal TaxRate, decimal TaxExemptMonthly, decimal OvertimeMultiplier)
{
    /// <summary>EXPERIMENTAL, not legally certified. Placeholder defaults that the owner must confirm per country and year.</summary>
    public static PayrollSettings Defaults => new(0.11m, 0.1875m, 0m, 100000m, 0m, 0m, 1.35m);
}

/// <summary>LH-043 payroll runs. Experimental calculation values, not legally certified.</summary>
public class PayrollService : TenantService
{
    public PayrollService(TenantDbFactory f, Guid t, Guid? u = null) : base(f, t, u) { }

    private static readonly Dictionary<string, Func<PayrollSettings, decimal, PayrollSettings>> Keys = new()
    {
        ["payroll.insurance.employee.rate"] = (s, v) => s with { InsuranceEmployeeRate = v },
        ["payroll.insurance.employer.rate"] = (s, v) => s with { InsuranceEmployerRate = v },
        ["payroll.insurance.min"] = (s, v) => s with { InsurableMin = v },
        ["payroll.insurance.max"] = (s, v) => s with { InsurableMax = v },
        ["payroll.tax.rate"] = (s, v) => s with { TaxRate = v },
        ["payroll.tax.exempt"] = (s, v) => s with { TaxExemptMonthly = v },
        ["payroll.overtime.multiplier"] = (s, v) => s with { OvertimeMultiplier = v },
    };

    public async Task SetSettingAsync(string key, decimal value)
    {
        if (!Keys.ContainsKey(key)) throw new DomainRuleException($"Unknown payroll setting '{key}'.");
        await using var db = Db();
        var s = await db.TenantSettings.FirstOrDefaultAsync(x => x.Key == key);
        if (s == null) db.TenantSettings.Add(new Domain.Finance.TenantSetting { TenantId = TenantId, Key = key, Value = value.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        else s.Value = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await db.SaveChangesAsync();
    }

    public static (decimal gross, decimal insurance, decimal employer, decimal tax, decimal net) Calculate(
        PayrollSettings s, decimal basic, decimal allowances, decimal overtime, decimal loan)
    {
        var gross = basic + allowances + overtime;
        var insurable = Math.Min(Math.Max(basic + allowances, s.InsurableMin), s.InsurableMax);
        var ins = Money.Round(insurable * s.InsuranceEmployeeRate);
        var emp = Money.Round(insurable * s.InsuranceEmployerRate);
        var tax = Money.Round(Math.Max(0, gross - ins - s.TaxExemptMonthly) * s.TaxRate);
        return (gross, ins, emp, tax, gross - ins - tax - loan);
    }

    public async Task<PayrollRun> PrepareAsync(int year, int month, Guid preparedBy, IDictionary<Guid, decimal>? overtimeHours = null)
    {
        await using var db = Db();
        if (await db.PayrollRuns.AnyAsync(r => r.Year == year && r.Month == month)) throw new DomainRuleException("A payroll run already exists for this month.");
        var s = PayrollSettings.Defaults;
        foreach (var kv in await db.TenantSettings.AsNoTracking().Where(x => x.Key.StartsWith("payroll.")).ToListAsync())
            if (Keys.TryGetValue(kv.Key, out var apply) && decimal.TryParse(kv.Value, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var v)) s = apply(s, v);
        var run = new PayrollRun { TenantId = TenantId, Year = year, Month = month, PreparedBy = preparedBy, SettingsSnapshot = JsonSerializer.Serialize(s) };
        db.PayrollRuns.Add(run);
        var first = new DateOnly(year, month, 1); var last = first.AddMonths(1).AddDays(-1);
        foreach (var e in await db.Employees.AsNoTracking().Where(x => x.HireDate <= last && (x.TerminationDate == null || x.TerminationDate >= first)).ToListAsync())
        {
            var allow = await db.EmployeeAllowances.Where(a => a.EmployeeId == e.Id).SumAsync(a => (decimal?)a.Amount) ?? 0;
            var otH = overtimeHours != null && overtimeHours.TryGetValue(e.Id, out var h) ? h : 0;
            var ot = Money.Round(otH * (e.BasicSalary / 30m / 8m) * s.OvertimeMultiplier);
            var loan = await db.LoanInstalments.Where(i => i.Status == "Due" && i.Year == year && i.Month == month && db.Loans.Any(l => l.Id == i.LoanId && l.EmployeeId == e.Id)).SumAsync(i => (decimal?)i.Amount) ?? 0;
            var cc = await db.EmployeeAssignments.AsNoTracking().Where(a => a.EmployeeId == e.Id && a.FromDate <= last && (a.ToDate == null || a.ToDate >= last)).Select(a => (Guid?)a.CostCentreId).FirstOrDefaultAsync();
            var c = Calculate(s, e.BasicSalary, allow, ot, loan);
            db.PayrollLines.Add(new PayrollLine { TenantId = TenantId, RunId = run.Id, EmployeeId = e.Id, CostCentreId = cc, Basic = e.BasicSalary, Allowances = allow, Overtime = ot,
                Gross = c.gross, Insurance = c.insurance, EmployerInsurance = c.employer, Tax = c.tax, LoanDeduction = loan, Net = c.net });
        }
        await db.SaveChangesAsync();
        return run;
    }

    /// <summary>Segregation of duties: the preparer cannot approve. An approved run is a frozen snapshot.</summary>
    public async Task ApproveAsync(Guid runId, Guid approver)
    {
        await using var db = Db();
        var run = await db.PayrollRuns.FirstAsync(r => r.Id == runId);
        if (run.Status == "Approved") throw new DomainRuleException("This run is already approved.");
        if (run.PreparedBy == approver) throw new DomainRuleException("The person who prepared the payroll cannot approve it.");
        run.Status = "Approved"; run.ApprovedBy = approver;
        var lines = await db.PayrollLines.Where(l => l.RunId == runId && l.LoanDeduction > 0).Select(l => l.EmployeeId).ToListAsync();
        foreach (var i in await db.LoanInstalments.Where(i => i.Status == "Due" && i.Year == run.Year && i.Month == run.Month).ToListAsync())
            if (await db.Loans.AnyAsync(l => l.Id == i.LoanId && lines.Contains(l.EmployeeId))) i.Status = "Paid";
        await db.SaveChangesAsync();
    }

    private static readonly (string Key, string Default)[] AccountKeys =
    {
        ("payroll.account.expense", "5000"), ("payroll.account.net", "2100"), ("payroll.account.insurance", "2110"),
        ("payroll.account.tax", "2120"), ("payroll.account.loans", "1300"),
    };

    /// <summary>Native standalone mode: an approved run posts one balanced journal, with lines by cost centre. Idempotent per run.</summary>
    public async Task<LedgerHub.Domain.Ledger.Journal> PostToLedgerAsync(Guid runId)
    {
        await using var db = Db();
        var run = await db.PayrollRuns.FirstAsync(r => r.Id == runId);
        if (run.Status != "Approved") throw new DomainRuleException("Only an approved payroll run can be posted to the ledger.");
        if (run.JournalId != null) return await db.Journals.AsNoTracking().FirstAsync(j => j.Id == run.JournalId);
        var map = new Dictionary<string, string>();
        foreach (var (k, d) in AccountKeys) map[k] = (await db.TenantSettings.AsNoTracking().FirstOrDefaultAsync(x => x.Key == k))?.Value ?? d;
        var lines = await db.PayrollLines.AsNoTracking().Where(l => l.RunId == runId).ToListAsync();
        var firstDay = new DateOnly(run.Year, run.Month, 1); var lastDay = firstDay.AddMonths(1).AddDays(-1);
        var assignments = await db.ProjectAssignments.AsNoTracking()
            .Where(a => a.FromDate <= lastDay && (a.ToDate == null || a.ToDate >= firstDay)).ToListAsync();
        var buckets = PayrollProjectSplit.Build(lines, assignments);
        var posting = new List<PostingLine>();
        foreach (var g in buckets.GroupBy(b => new { b.CostCentreId, b.ProjectId }))
        {
            var expense = g.Sum(l => l.Gross + l.EmployerInsurance);
            var insurance = g.Sum(l => l.Insurance + l.EmployerInsurance);
            void Cr(string key, decimal amt) { if (amt > 0) posting.Add(new PostingLine(map[key], 0, amt, g.Key.CostCentreId, g.Key.ProjectId)); }
            if (expense > 0) posting.Add(new PostingLine(map["payroll.account.expense"], expense, 0, g.Key.CostCentreId, g.Key.ProjectId));
            Cr("payroll.account.net", g.Sum(l => l.Net));
            Cr("payroll.account.insurance", insurance);
            Cr("payroll.account.tax", g.Sum(l => l.Tax));
            Cr("payroll.account.loans", g.Sum(l => l.Loan));
        }
        var last = new DateOnly(run.Year, run.Month, 1).AddMonths(1).AddDays(-1);
        var j = await new LedgerService(F, TenantId, UserId).PostAsync(last, $"Payroll {run.Year}-{run.Month:00}", posting, "PayrollRun", run.Id);
        run.JournalId = j.Id;
        await db.SaveChangesAsync();
        return j;
    }

    /// <summary>Posts the mirror entry and frees the run to be posted again.</summary>
    public async Task ReverseLedgerPostingAsync(Guid runId, string reason)
    {
        await using var db = Db();
        var run = await db.PayrollRuns.FirstAsync(r => r.Id == runId);
        if (run.JournalId == null) throw new DomainRuleException("This run has no ledger posting.");
        await new LedgerService(F, TenantId, UserId).ReverseAsync(run.JournalId.Value, null, reason);
        run.JournalId = null;
        await db.SaveChangesAsync();
    }

    public async Task RecalculateAsync(Guid runId)
    {
        await using var db = Db();
        if ((await db.PayrollRuns.AsNoTracking().FirstAsync(r => r.Id == runId)).Status == "Approved")
            throw new DomainRuleException("An approved run is frozen and cannot be recalculated.");
        throw new DomainRuleException("Create a new draft run for a recalculation.");
    }
}

public record LabourCostRow(int Year, int Month, Guid? CostCentreId, decimal Basic, decimal Allowances, decimal Overtime, decimal EmployerInsurance, decimal Total, Guid? ProjectId = null);

/// <summary>LH-097: one payroll line split across the projects its worker is assigned to.</summary>
public record PayrollBucket(Guid? CostCentreId, Guid? ProjectId, decimal Basic, decimal Allowances, decimal Overtime,
    decimal Gross, decimal EmployerInsurance, decimal Net, decimal Insurance, decimal Tax, decimal Loan);

/// <summary>LH-097. Splits payroll lines by the worker's dated project shares. Every line is always fully allocated: a share
/// below 100 leaves the rest unassigned, so the parts add back to the line and the journal still balances.</summary>
public static class PayrollProjectSplit
{
    public static List<PayrollBucket> Build(IEnumerable<PayrollLine> lines, IEnumerable<ProjectAssignment> assignments)
    {
        var byEmp = assignments.Where(a => a.SharePct > 0).GroupBy(a => a.EmployeeId)
            .ToDictionary(g => g.Key, g => g.OrderBy(a => a.FromDate).ToList());
        var outp = new List<PayrollBucket>();
        foreach (var l in lines)
        {
            var shares = byEmp.TryGetValue(l.EmployeeId, out var list) ? list : new List<ProjectAssignment>();
            if (shares.Count == 0) { outp.Add(Whole(l, null)); continue; }
            var total = shares.Sum(a => a.SharePct);
            var fractions = total > 100m ? shares.Select(a => a.SharePct / total).ToList() : shares.Select(a => a.SharePct / 100m).ToList();
            var projects = shares.Select(a => (Guid?)a.ProjectId).ToList();
            var used = fractions.Sum();
            if (used < 1m) { fractions.Add(1m - used); projects.Add(null); }
            var basic = Allocate(l.Basic, fractions); var allow = Allocate(l.Allowances, fractions); var ot = Allocate(l.Overtime, fractions);
            var gross = Allocate(l.Gross, fractions); var empIns = Allocate(l.EmployerInsurance, fractions);
            var net = Allocate(l.Net, fractions); var ins = Allocate(l.Insurance, fractions);
            var tax = Allocate(l.Tax, fractions); var loan = Allocate(l.LoanDeduction, fractions);
            for (var i = 0; i < fractions.Count; i++)
                outp.Add(new PayrollBucket(l.CostCentreId, projects[i], basic[i], allow[i], ot[i], gross[i], empIns[i], net[i], ins[i], tax[i], loan[i]));
        }
        return outp;
    }

    private static PayrollBucket Whole(PayrollLine l, Guid? projectId) =>
        new(l.CostCentreId, projectId, l.Basic, l.Allowances, l.Overtime, l.Gross, l.EmployerInsurance, l.Net, l.Insurance, l.Tax, l.LoanDeduction);

    /// <summary>Rounds every part but the last, and gives the last the remainder, so the parts always add to the total.</summary>
    private static decimal[] Allocate(decimal total, IReadOnlyList<decimal> fractions)
    {
        var res = new decimal[fractions.Count]; decimal acc = 0;
        for (var i = 0; i < fractions.Count; i++)
        {
            if (i == fractions.Count - 1) res[i] = total - acc;
            else { res[i] = Money.Round(total * fractions[i]); acc += res[i]; }
        }
        return res;
    }
}

/// <summary>LH-045. Labour cost from approved payroll runs, per month, cost centre and project. Total = gross + employer insurance, the same amount the payroll journal debits to salary expense.</summary>
public class LabourCostService : TenantService
{
    public LabourCostService(TenantDbFactory f, Guid t, Guid? u = null) : base(f, t, u) { }

    public async Task<List<LabourCostRow>> ReportAsync(int fromYear, int fromMonth, int toYear, int toMonth,
        Guid? costCentreId = null, Guid? projectId = null)
    {
        await using var db = Db();
        int a = fromYear * 12 + fromMonth, b = toYear * 12 + toMonth;
        var runs = await db.PayrollRuns.AsNoTracking()
            .Where(r => r.Status == "Approved" && r.Year * 12 + r.Month >= a && r.Year * 12 + r.Month <= b)
            .Select(r => new { r.Id, r.Year, r.Month }).ToListAsync();
        var ids = runs.Select(r => r.Id).ToList();
        var lines = await db.PayrollLines.AsNoTracking().Where(l => ids.Contains(l.RunId)).ToListAsync();
        var fromDay = new DateOnly(fromYear, fromMonth, 1);
        var toDay = new DateOnly(toYear, toMonth, 1).AddMonths(1).AddDays(-1);
        var assignments = await db.ProjectAssignments.AsNoTracking()
            .Where(x => x.FromDate <= toDay && (x.ToDate == null || x.ToDate >= fromDay)).ToListAsync();
        var rows = new List<LabourCostRow>();
        foreach (var run in runs)
        {
            var split = PayrollProjectSplit.Build(lines.Where(l => l.RunId == run.Id), assignments);
            foreach (var g in split.GroupBy(x => new { x.CostCentreId, x.ProjectId }))
            {
                if (costCentreId != null && g.Key.CostCentreId != costCentreId) continue;
                if (projectId != null && g.Key.ProjectId != projectId) continue;
                rows.Add(new LabourCostRow(run.Year, run.Month, g.Key.CostCentreId, g.Sum(x => x.Basic), g.Sum(x => x.Allowances),
                    g.Sum(x => x.Overtime), g.Sum(x => x.EmployerInsurance), g.Sum(x => x.Gross + x.EmployerInsurance), g.Key.ProjectId));
            }
        }
        return rows.OrderBy(r => r.Year).ThenBy(r => r.Month).ToList();
    }
}
