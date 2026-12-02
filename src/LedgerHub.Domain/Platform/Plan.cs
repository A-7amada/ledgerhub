namespace LedgerHub.Domain.Platform;

/// <summary>Plan by company size band. Prices are placeholders owned by the owner decision, not hard-coded in logic.</summary>
public class Plan
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public int MinEmployees { get; set; }
    public int MaxEmployees { get; set; }
}
