using LedgerHub.Domain.Common;

namespace LedgerHub.Domain.Master;

public class DomainRuleException : Exception
{
    public DomainRuleException(string message) : base(message) { }
}

public class Branch : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Code { get; set; } = "";
    public string NameAr { get; set; } = "";
    public string NameEn { get; set; } = "";
    public bool IsActive { get; set; } = true;
}

public class Unit : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
}

/// <summary>1 FromUnit = Factor ToUnit.</summary>
public class UnitConversion : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid FromUnitId { get; set; }
    public Guid ToUnitId { get; set; }
    public decimal Factor { get; set; }
}

public class TaxCode : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "VAT"; // VAT or Withholding
}

/// <summary>A rate valid from EffectiveFrom until the next rate. Documents keep the rate they used.</summary>
public class TaxRate : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid TaxCodeId { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public decimal Rate { get; set; }
}

public class Item : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Code { get; set; } = "";
    public string NameAr { get; set; } = "";
    public string NameEn { get; set; } = "";
    public Guid UnitId { get; set; }
    public Guid? TaxCodeId { get; set; }
    public string? EtaCode { get; set; }
}

public class Party : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Kind { get; set; } = "Customer"; // Customer or Supplier
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string? TaxId { get; set; }
    public decimal CreditLimit { get; set; }
    public int PaymentTermsDays { get; set; }
}

public class PartyContact : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid PartyId { get; set; }
    public string Name { get; set; } = "";
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
}

public class Currency : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsBase { get; set; }
}

/// <summary>1 unit of Currency = Rate base currency (EGP), valid on Date.</summary>
public class ExchangeRate : ITenantOwned
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string CurrencyCode { get; set; } = "";
    public DateOnly Date { get; set; }
    public decimal Rate { get; set; }
}
