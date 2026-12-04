using LedgerHub.Domain.Master;
using LedgerHub.Infrastructure.Eta;
using Xunit;

namespace LedgerHub.Tests;

public class EtaDocumentTests
{
    static EtaInvoiceInput Sample(string code = "EG-123456789-1001") => new("INV-1", new DateTime(2026, 12, 4, 9, 30, 0, DateTimeKind.Utc),
        new EtaParty("123456789", "Seller Co", "B"), new EtaParty("987654321", "Buyer Co", "B"),
        new[]
        {
            new EtaLine("Widget", "EGS", code, "EA", 3m, 33.333m, 10m, 14m),
            new EtaLine("Service", "GS1", "6221234567890", "EA", 1m, 100m, 0m, 0m),
        });

    [Fact]
    public void T1_golden_file_is_stable()
    {
        var json = EtaDocumentBuilder.Build(Sample());
        var path = Path.Combine(AppContext.BaseDirectory, "golden", "eta-invoice-1.json");
        if (Environment.GetEnvironmentVariable("UPDATE_GOLDEN") == "1") File.WriteAllText(path, json);
        Assert.Equal(File.ReadAllText(path).Trim(), json);
        Assert.Equal(json, EtaDocumentBuilder.Build(Sample())); // deterministic
    }

    [Fact]
    public void T2_signature_verifies_and_detects_tampering()
    {
        using var s = new LocalRsaSigner();
        var json = EtaDocumentBuilder.Build(Sample());
        var sig = s.Sign(json);
        Assert.True(s.Verify(json, sig));
        Assert.False(s.Verify(json.Replace("Widget", "Gadget"), sig));
        Assert.False(s.Verify(json, "not-base64!"));
    }

    [Fact]
    public void T3_rounding_is_half_away_from_zero_at_five_places()
    {
        var one = new EtaInvoiceInput("X", DateTime.UtcNow, new("1", "a", "B"), new("2", "b", "B"),
            new[] { new EtaLine("x", "EGS", "C1", "EA", 1m, 0.000005m, 0m, 0m) });
        Assert.Contains("\"salesTotal\":0.00001", EtaDocumentBuilder.Build(one));
        Assert.Equal(2.35m, EtaDocumentBuilder.R2(2.345m));
    }

    [Fact]
    public void LH054_T1_missing_item_code_blocks()
    {
        Assert.Throws<DomainRuleException>(() => EtaDocumentBuilder.Build(Sample("")));
    }
}
