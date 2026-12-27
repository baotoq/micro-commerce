using System.Collections.Concurrent;
using MicroCommerce.ApiService.Features.Buying.Payments;
using MicroCommerce.ApiService.Features.SimulatedProvider;
using MicroCommerce.Domain.Buying;
using MicroCommerce.Domain.Catalog;

namespace MicroCommerce.FunctionalTests;

/// <summary>When the payment provider should be unavailable. Each fault names a Checkout or an attempt, because tests share the app.</summary>
public sealed class PaymentFaults
{
    private readonly ConcurrentDictionary<Guid, byte> _checkouts = new();
    private readonly ConcurrentDictionary<Guid, int> _refunds = new();

    public void FailNextStart(Guid checkoutId) => _checkouts[checkoutId] = 0;

    public void FailRefunds(Guid attemptId, int times) => _refunds[attemptId] = times;

    public bool TryConsumeStart(string returnPath) => _checkouts.TryRemove(Guid.Parse(returnPath.Split('/')[^1]), out _);

    public bool TryConsumeRefund(Guid attemptId) =>
        _refunds.TryGetValue(attemptId, out var left) && left > 0 && _refunds.TryUpdate(attemptId, left - 1, left);
}

/// <summary>The simulated provider, except where <see cref="PaymentFaults"/> makes it fail.</summary>
public sealed class FaultInjectingPaymentProvider(SimulatedPaymentProvider inner, PaymentFaults faults) : IPaymentProvider
{
    public Task<string> StartAsync(PaymentRequest request, CancellationToken ct) =>
        faults.TryConsumeStart(request.ReturnPath)
            ? throw new PaymentProviderUnavailableException("Injected provider failure")
            : inner.StartAsync(request, ct);

    /// <summary>Pays, but reports a failure: the caller must ask again without paying twice.</summary>
    public async Task RefundAsync(RefundId id, PaymentAttemptId attemptId, Money amount, CancellationToken ct)
    {
        await inner.RefundAsync(id, attemptId, amount, ct);
        if (faults.TryConsumeRefund(attemptId.Value)) throw new PaymentProviderUnavailableException("Injected provider failure");
    }
}
