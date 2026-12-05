using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LedgerHub.Infrastructure.Payments;

/// <summary>
/// LH-082: the provider the product ships with. It has no account and moves no money: it hands the payer a
/// checkout page on this site and signs the callback exactly the way a real provider does, so the webhook path,
/// the signature check and the idempotency exercised here are the real ones.
/// </summary>
public class ManualPaymentProvider : IPaymentProvider
{
    private readonly string _key;
    public ManualPaymentProvider(string? webhookKey)
        => _key = string.IsNullOrWhiteSpace(webhookKey) ? "dev-manual-key" : webhookKey!;

    public string Name => "manual";

    public Task<CheckoutSession> CreateCheckoutAsync(Guid tenantId, string planCode, decimal amount, string currency, string returnUrl)
    {
        var reference = "MAN-" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
        return Task.FromResult(new CheckoutSession(reference, $"/Billing/Checkout/{reference}"));
    }

    public string Sign(string eventId, string kind, string reference, decimal amount)
    {
        var body = $"{eventId}|{kind}|{reference}|{amount.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        using var h = new HMACSHA256(Encoding.UTF8.GetBytes(_key));
        return Convert.ToHexString(h.ComputeHash(Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
    }

    public PaymentNotification? ReadNotification(string rawBody, string signature)
    {
        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            var r = doc.RootElement;
            var eventId = r.GetProperty("eventId").GetString() ?? "";
            var kind = r.GetProperty("kind").GetString() ?? "";
            var reference = r.GetProperty("reference").GetString() ?? "";
            var amount = r.GetProperty("amount").GetDecimal();
            if (string.IsNullOrWhiteSpace(eventId) || string.IsNullOrWhiteSpace(reference)) return null;
            var expected = Sign(eventId, kind, reference, amount);
            return string.Equals(expected, signature, StringComparison.OrdinalIgnoreCase)
                ? new PaymentNotification(eventId, kind, reference, amount)
                : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>What the checkout page posts back: the same JSON and signature a real provider would send.</summary>
    public (string Body, string Signature) BuildCallback(string eventId, string kind, string reference, decimal amount)
    {
        var body = JsonSerializer.Serialize(new { eventId, kind, reference, amount });
        return (body, Sign(eventId, kind, reference, amount));
    }
}
