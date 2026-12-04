using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LedgerHub.Domain.Master;

namespace LedgerHub.Infrastructure.Eta;

public record EtaParty(string TaxId, string Name, string Type); // Type: B business, P person
public record EtaLine(string Description, string ItemType, string ItemCode, string UnitType, decimal Quantity, decimal UnitPrice, decimal DiscountPct, decimal VatRate);
public record EtaInvoiceInput(string InternalId, DateTime IssuedUtc, EtaParty Issuer, EtaParty Receiver, IReadOnlyList<EtaLine> Lines, string DocumentType = "I");

/// <summary>
/// LH-051 / LH-054. Builds the e-invoice document deterministically. EXPERIMENTAL: field names follow our reading of the public ETA SDK (v1.0 invoice layout)
/// and are NOT yet validated against ETA preprod, which needs a registered taxpayer. Item codes (GS1 or EGS) are mandatory per line.
/// </summary>
public static class EtaDocumentBuilder
{
    public const string SchemaVersion = "1.0";

    public static decimal R5(decimal v) => Math.Round(v, 5, MidpointRounding.AwayFromZero);
    public static decimal R2(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    public static string Build(EtaInvoiceInput i)
    {
        if (i.Lines.Count == 0) throw new DomainRuleException("An e-invoice needs at least one line.");
        foreach (var l in i.Lines)
            if (string.IsNullOrWhiteSpace(l.ItemCode) || (l.ItemType != "GS1" && l.ItemType != "EGS"))
                throw new DomainRuleException($"Line '{l.Description}' has no valid GS1/EGS item code. E-invoicing needs a code on every line.");
        decimal sales = 0, disc = 0, net = 0, vat = 0;
        var lines = new List<SortedDictionary<string, object>>();
        foreach (var l in i.Lines)
        {
            var salesTotal = R5(l.Quantity * l.UnitPrice);
            var discount = R5(salesTotal * l.DiscountPct / 100m);
            var netTotal = R5(salesTotal - discount);
            var tax = R5(netTotal * l.VatRate / 100m);
            sales += salesTotal; disc += discount; net += netTotal; vat += tax;
            lines.Add(new SortedDictionary<string, object>
            {
                ["description"] = l.Description, ["itemType"] = l.ItemType, ["itemCode"] = l.ItemCode, ["unitType"] = l.UnitType,
                ["quantity"] = l.Quantity, ["unitValue"] = l.UnitPrice, ["salesTotal"] = salesTotal, ["discount"] = discount,
                ["netTotal"] = netTotal, ["vatRate"] = l.VatRate, ["vatAmount"] = tax, ["total"] = R5(netTotal + tax),
            });
        }
        var doc = new SortedDictionary<string, object>
        {
            ["documentTypeVersion"] = SchemaVersion, ["documentType"] = i.DocumentType, ["internalID"] = i.InternalId,
            ["dateTimeIssued"] = i.IssuedUtc.ToString("yyyy-MM-ddTHH:mm:ss'Z'"),
            ["issuer"] = new SortedDictionary<string, object> { ["id"] = i.Issuer.TaxId, ["name"] = i.Issuer.Name, ["type"] = i.Issuer.Type },
            ["receiver"] = new SortedDictionary<string, object> { ["id"] = i.Receiver.TaxId, ["name"] = i.Receiver.Name, ["type"] = i.Receiver.Type },
            ["invoiceLines"] = lines,
            ["totalSalesAmount"] = R5(sales), ["totalDiscountAmount"] = R5(disc), ["netAmount"] = R5(net),
            ["taxTotal"] = R5(vat), ["totalAmount"] = R5(net + vat),
        };
        return JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = false });
    }
}

public interface IEtaSigner
{
    string Sign(string canonicalDocument);
    bool Verify(string canonicalDocument, string signature);
}

/// <summary>Local RSA-SHA256 signer for tests and preprod rehearsals. The real ETA flow needs the taxpayer's certificate on a token (CAdES), which is not available here.</summary>
public sealed class LocalRsaSigner : IEtaSigner, IDisposable
{
    private readonly RSA _rsa;
    public LocalRsaSigner(RSA? rsa = null) => _rsa = rsa ?? RSA.Create(2048);
    public string Sign(string d) => Convert.ToBase64String(_rsa.SignData(Encoding.UTF8.GetBytes(d), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
    public bool Verify(string d, string sig)
    {
        try { return _rsa.VerifyData(Encoding.UTF8.GetBytes(d), Convert.FromBase64String(sig), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1); }
        catch (FormatException) { return false; }
    }
    public void Dispose() => _rsa.Dispose();
}
