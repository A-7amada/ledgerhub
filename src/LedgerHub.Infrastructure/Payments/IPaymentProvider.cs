namespace LedgerHub.Infrastructure.Payments;

public record CheckoutSession(string Reference, string RedirectUrl);

/// <summary>A verified callback: the signature already checked out, so the service trusts these fields.</summary>
public record PaymentNotification(string EventId, string Kind, string Reference, decimal Amount);

/// <summary>
/// LH-082: a payment provider behind an interface. Paymob or Fawry plug in here when there is an account;
/// nothing above this interface knows which provider is in use, so the product runs with none.
/// </summary>
public interface IPaymentProvider
{
    string Name { get; }
    Task<CheckoutSession> CreateCheckoutAsync(Guid tenantId, string planCode, decimal amount, string currency, string returnUrl);
    /// <summary>Null when the signature does not verify: an unsigned callback is not a payment.</summary>
    PaymentNotification? ReadNotification(string rawBody, string signature);
    string Sign(string eventId, string kind, string reference, decimal amount);
}

public static class PaymentKinds
{
    public const string Succeeded = "payment.succeeded";
    public const string Failed = "payment.failed";
}
