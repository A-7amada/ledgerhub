using LedgerHub.Domain.Finance;
using LedgerHub.Domain.Master;
using LedgerHub.Domain.Tenancy;
using LedgerHub.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerHub.Infrastructure.Services;

/// <summary>Base for per-tenant services. Every call runs as the app role, so RLS applies.</summary>
public abstract class TenantService
{
    protected readonly TenantDbFactory F;
    protected readonly Guid TenantId;
    protected readonly Guid? UserId;
    protected TenantService(TenantDbFactory f, Guid tenantId, Guid? userId = null) { F = f; TenantId = tenantId; UserId = userId; }
    protected AppDbContext Db() => F.Create(TenantId, UserId);
}

/// <summary>LH-020 company structure.</summary>
public class OrganizationService : TenantService
{
    public OrganizationService(TenantDbFactory f, Guid t, Guid? u = null) : base(f, t, u) { }

    public async Task<CostCentre> AddCostCentreAsync(string code, string nameAr, string nameEn, Guid? parentId = null)
    {
        await using var db = Db();
        if (await db.CostCentres.AnyAsync(x => x.Code == code))
            throw new DomainRuleException($"Cost centre code '{code}' already exists.");
        if (parentId != null && !await db.CostCentres.AnyAsync(x => x.Id == parentId))
            throw new DomainRuleException("Parent cost centre not found.");
        var c = new CostCentre { TenantId = TenantId, Code = code, NameAr = nameAr, NameEn = nameEn, ParentId = parentId };
        db.CostCentres.Add(c);
        await db.SaveChangesAsync();
        // LH-141: cost centres flow back to PeopleHub through the worker, which signs with the link secret. Unlinked companies queue nothing.
        await Outbox.QueueAsync(F, TenantId, "costcentre.upsert", new { code = c.Code, nameAr = c.NameAr, nameEn = c.NameEn });
        return c;
    }

    public async Task DeactivateCostCentreAsync(Guid id)
    {
        await using var db = Db();
        var c = await db.CostCentres.FirstAsync(x => x.Id == id);
        c.IsActive = false;
        await db.SaveChangesAsync();
    }

    /// <summary>Unused leaf cost centres can be deleted. Used ones, and ones with children, can only be deactivated.</summary>
    public async Task DeleteCostCentreAsync(Guid id)
    {
        await using var db = Db();
        var c = await db.CostCentres.FirstAsync(x => x.Id == id);
        if (c.IsUsed) throw new DomainRuleException("This cost centre is used by documents. Deactivate it instead.");
        if (await db.CostCentres.AnyAsync(x => x.ParentId == id))
            throw new DomainRuleException("This cost centre has children. Deactivate it instead.");
        db.CostCentres.Remove(c);
        await db.SaveChangesAsync();
    }

    public async Task<List<CostCentre>> TreeAsync()
    {
        await using var db = Db();
        return await db.CostCentres.AsNoTracking().OrderBy(x => x.Code).ToListAsync();
    }

    public async Task<Branch> AddBranchAsync(string code, string nameAr, string nameEn)
    {
        await using var db = Db();
        if (await db.Branches.AnyAsync(x => x.Code == code)) throw new DomainRuleException($"Branch code '{code}' already exists.");
        var b = new Branch { TenantId = TenantId, Code = code, NameAr = nameAr, NameEn = nameEn };
        db.Branches.Add(b);
        await db.SaveChangesAsync();
        return b;
    }
}

/// <summary>LH-021 chart of accounts.</summary>
public class ChartService : TenantService
{
    public ChartService(TenantDbFactory f, Guid t, Guid? u = null) : base(f, t, u) { }

    public async Task<Account> AddAccountAsync(string code, string nameAr, string nameEn, string type, bool isPosting = true, Guid? parentId = null)
    {
        await using var db = Db();
        if (await db.Accounts.AnyAsync(x => x.Code == code)) throw new DomainRuleException($"Account code '{code}' already exists.");
        var a = new Account { TenantId = TenantId, Code = code, NameAr = nameAr, NameEn = nameEn, Type = type, IsPosting = isPosting, ParentId = parentId };
        db.Accounts.Add(a);
        await db.SaveChangesAsync();
        return a;
    }

    /// <summary>Throws unless the account can take postings. Used by the posting service (Sprint 3).</summary>
    public async Task EnsurePostableAsync(string code)
    {
        await using var db = Db();
        var a = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(x => x.Code == code)
                ?? throw new DomainRuleException($"Account '{code}' not found.");
        if (!a.IsPosting) throw new DomainRuleException($"Account '{code}' is a group account. Post to one of its sub-accounts.");
        if (!a.IsActive) throw new DomainRuleException($"Account '{code}' is inactive.");
    }
}

/// <summary>LH-022 items, units, tax.</summary>
public class ItemService : TenantService
{
    public ItemService(TenantDbFactory f, Guid t, Guid? u = null) : base(f, t, u) { }

    public async Task<Unit> AddUnitAsync(string code, string name)
    {
        await using var db = Db();
        var u = new Unit { TenantId = TenantId, Code = code, Name = name };
        db.Units.Add(u);
        await db.SaveChangesAsync();
        return u;
    }

    public async Task AddConversionAsync(Guid from, Guid to, decimal factor)
    {
        if (factor <= 0) throw new DomainRuleException("Conversion factor must be greater than zero.");
        await using var db = Db();
        db.UnitConversions.Add(new UnitConversion { TenantId = TenantId, FromUnitId = from, ToUnitId = to, Factor = factor });
        await db.SaveChangesAsync();
    }

    public async Task<decimal> ConvertAsync(decimal qty, Guid from, Guid to)
    {
        if (from == to) return qty;
        await using var db = Db();
        var direct = await db.UnitConversions.AsNoTracking().FirstOrDefaultAsync(x => x.FromUnitId == from && x.ToUnitId == to);
        if (direct != null) return qty * direct.Factor;
        var inverse = await db.UnitConversions.AsNoTracking().FirstOrDefaultAsync(x => x.FromUnitId == to && x.ToUnitId == from);
        if (inverse != null) return qty / inverse.Factor;
        throw new DomainRuleException("No conversion defined between these units.");
    }

    public async Task<TaxCode> AddTaxCodeAsync(string code, string name, string kind, decimal rate, DateOnly from)
    {
        await using var db = Db();
        var t = new TaxCode { TenantId = TenantId, Code = code, Name = name, Kind = kind };
        db.TaxCodes.Add(t);
        db.TaxRates.Add(new TaxRate { TenantId = TenantId, TaxCodeId = t.Id, EffectiveFrom = from, Rate = rate });
        await db.SaveChangesAsync();
        return t;
    }

    public async Task AddTaxRateAsync(Guid taxCodeId, DateOnly from, decimal rate)
    {
        await using var db = Db();
        db.TaxRates.Add(new TaxRate { TenantId = TenantId, TaxCodeId = taxCodeId, EffectiveFrom = from, Rate = rate });
        await db.SaveChangesAsync();
    }

    /// <summary>Rate in force on a date. Callers store the result on the document so later changes do not touch it.</summary>
    public async Task<decimal> RateOnAsync(Guid taxCodeId, DateOnly date)
    {
        await using var db = Db();
        var r = await db.TaxRates.AsNoTracking().Where(x => x.TaxCodeId == taxCodeId && x.EffectiveFrom <= date)
            .OrderByDescending(x => x.EffectiveFrom).FirstOrDefaultAsync();
        return r?.Rate ?? throw new DomainRuleException("No tax rate in force on that date.");
    }

    public async Task<Item> AddItemAsync(string code, string nameAr, string nameEn, Guid unitId, Guid? taxCodeId, string? etaCode = null)
    {
        await using var db = Db();
        var i = new Item { TenantId = TenantId, Code = code, NameAr = nameAr, NameEn = nameEn, UnitId = unitId, TaxCodeId = taxCodeId, EtaCode = etaCode };
        db.Items.Add(i);
        await db.SaveChangesAsync();
        return i;
    }
}

public record PartyResult(Party Party, string? Warning);

/// <summary>LH-023 customers and suppliers.</summary>
public class PartyService : TenantService
{
    public PartyService(TenantDbFactory f, Guid t, Guid? u = null) : base(f, t, u) { }

    public static bool IsValidEgyptTaxId(string? id) => id is { Length: 9 } && id.All(char.IsAsciiDigit);

    public async Task<PartyResult> AddAsync(string kind, string code, string name, string? taxId, decimal creditLimit, int termsDays)
    {
        if (taxId != null && !IsValidEgyptTaxId(taxId)) throw new DomainRuleException("Tax ID must be exactly 9 digits.");
        await using var db = Db();
        string? warn = null;
        if (taxId != null && await db.Parties.AnyAsync(x => x.TaxId == taxId))
            warn = "Another party already uses this tax ID.";
        var p = new Party { TenantId = TenantId, Kind = kind, Code = code, Name = name, TaxId = taxId, CreditLimit = creditLimit, PaymentTermsDays = termsDays };
        db.Parties.Add(p);
        await db.SaveChangesAsync();
        return new PartyResult(p, warn);
    }

    public async Task AddContactAsync(Guid partyId, string name, string? phone, string? email, string? address)
    {
        await using var db = Db();
        db.PartyContacts.Add(new PartyContact { TenantId = TenantId, PartyId = partyId, Name = name, Phone = phone, Email = email, Address = address });
        await db.SaveChangesAsync();
    }
}

/// <summary>LH-026 currencies and rates. Base currency is EGP.</summary>
public class CurrencyService : TenantService
{
    public const string Base = "EGP";
    public CurrencyService(TenantDbFactory f, Guid t, Guid? u = null) : base(f, t, u) { }

    public async Task AddCurrencyAsync(string code, string name)
    {
        await using var db = Db();
        db.Currencies.Add(new Currency { TenantId = TenantId, Code = code, Name = name, IsBase = code == Base });
        await db.SaveChangesAsync();
    }

    public async Task SetRateAsync(string code, DateOnly date, decimal rate)
    {
        if (rate <= 0) throw new DomainRuleException("Rate must be greater than zero.");
        await using var db = Db();
        db.ExchangeRates.Add(new ExchangeRate { TenantId = TenantId, CurrencyCode = code, Date = date, Rate = rate });
        await db.SaveChangesAsync();
    }

    /// <summary>Rate to store on a document. Base currency is always 1. A foreign currency with no rate blocks the document.</summary>
    public async Task<decimal> RateOnAsync(string code, DateOnly date)
    {
        if (code == Base) return 1m;
        await using var db = Db();
        var r = await db.ExchangeRates.AsNoTracking().Where(x => x.CurrencyCode == code && x.Date <= date)
            .OrderByDescending(x => x.Date).FirstOrDefaultAsync();
        return r?.Rate ?? throw new DomainRuleException($"No {code} exchange rate on or before {date:yyyy-MM-dd}. Add a rate before saving this document.");
    }
}
