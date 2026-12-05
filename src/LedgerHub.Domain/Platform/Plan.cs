namespace LedgerHub.Domain.Platform;

/// <summary>What a plan turns on. A company gets these from its plan; no plan assigned means no restriction.</summary>
[Flags]
public enum PlanFeatures
{
    None = 0,
    /// <summary>Finance, sales, purchasing, inventory: the accounting product.</summary>
    Ledger = 1,
    /// <summary>Employees, payroll and the worker portal: the PeopleHub product.</summary>
    People = 2,
    /// <summary>PeopleHub integration: pairing, webhooks, posting from PeopleHub into the ledger.</summary>
    Integration = 4,
    All = Ledger | People | Integration,
}

/// <summary>Plan by company size band. Prices are placeholders owned by the owner decision, not hard-coded in logic.</summary>
public class Plan
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public int MinEmployees { get; set; }
    public int MaxEmployees { get; set; }
    /// <summary>LH-080: the modules this plan turns on (PlanFeatures flags).</summary>
    public int Features { get; set; } = (int)PlanFeatures.Ledger;
}
