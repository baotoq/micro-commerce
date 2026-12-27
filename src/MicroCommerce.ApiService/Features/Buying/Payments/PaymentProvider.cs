using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using MicroCommerce.Domain.Buying;
using MicroCommerce.Domain.Catalog;

namespace MicroCommerce.ApiService.Features.Buying.Payments;

/// <summary>What the provider needs to collect the money of one Payment Attempt.</summary>
public sealed record PaymentRequest(PaymentAttemptId AttemptId, Money Amount, string ReturnPath);

/// <summary>
/// The company that collects and returns the money. The rest of the app knows it only through this contract
/// and the confirmations it sends to <see cref="ReceiveConfirmationEndpoint"/>, so a real one can replace the
/// simulated one. Card and bank details stay with it (009 FR-011).
/// </summary>
public interface IPaymentProvider
{
    /// <summary>Opens the provider's page for an attempt and returns where the Buyer finds it.</summary>
    /// <exception cref="PaymentProviderUnavailableException">Nothing was started.</exception>
    Task<string> StartAsync(PaymentRequest request, CancellationToken ct);

    /// <summary>Returns money. The provider pays each <paramref name="id"/> once, however often it is asked.</summary>
    Task RefundAsync(RefundId id, PaymentAttemptId attemptId, Money amount, CancellationToken ct);
}

public sealed class PaymentProviderUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Stands in where no provider is configured, such as outside development: nothing can be paid.</summary>
public sealed class NoPaymentProvider : IPaymentProvider
{
    public Task<string> StartAsync(PaymentRequest request, CancellationToken ct) => throw Unavailable();

    public Task RefundAsync(RefundId id, PaymentAttemptId attemptId, Money amount, CancellationToken ct) => throw Unavailable();

    private static PaymentProviderUnavailableException Unavailable() => new("No payment provider is configured.");
}

/// <summary>What the provider reports about an attempt. The amount is what it received, or was asked for when it declined.</summary>
public sealed record PaymentConfirmation(Guid AttemptId, PaymentResult Result, long Amount);

[JsonConverter(typeof(JsonStringEnumConverter<PaymentResult>))]
public enum PaymentResult
{
    Approved,
    Declined,
}

public sealed class PaymentsOptions
{
    public const string Section = "Payments";

    /// <summary>
    /// The secret shared with the provider, which proves that a confirmation comes from it. Without one, a
    /// random key nobody knows keeps confirmations closed instead of open (Principle IV).
    /// </summary>
    public string ConfirmationKey { get; set; } = "";
}

/// <summary>Signs and checks confirmations: HMAC-SHA256 over the exact body, in hex.</summary>
public static class ConfirmationSignature
{
    public const string Header = "Payment-Signature";

    public static string Sign(string body, string key) =>
        Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(body)));

    public static bool IsValid(string body, string? signature, string key) =>
        signature is not null && CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(Sign(body, key)), Encoding.ASCII.GetBytes(signature.ToUpperInvariant()));
}
