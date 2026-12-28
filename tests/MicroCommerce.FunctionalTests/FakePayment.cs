using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using MicroCommerce.ApiService.Features.Buying.Payments;
using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.FunctionalTests;

/// <summary>
/// Stands in for Payment and keeps its promise: an Order is either paid or closed, never both. Payment's own tests check
/// that it does, and OrderExpiryTests runs the two together.
/// </summary>
public sealed class FakePayment : IPaymentClient
{
    private readonly Lock _lock = new();
    private readonly ConcurrentQueue<Guid> _refunds = new();
    private readonly Dictionary<Guid, (Guid AccountId, long Amount, DateTimeOffset Deadline)> _opened = [];
    private readonly Dictionary<Guid, DateTimeOffset?> _ended = [];

    /// <summary>The Orders whose money went back, once per request.</summary>
    public IReadOnlyCollection<Guid> Refunds => _refunds;

    public (Guid AccountId, long Amount, DateTimeOffset Deadline)? Opened(Guid orderId)
    {
        lock (_lock) return _opened.TryGetValue(orderId, out var opened) ? opened : null;
    }

    /// <summary>The Buyer pays. Returns null when Payment was told to close the Order first.</summary>
    public DateTimeOffset? Pay(Guid orderId)
    {
        lock (_lock)
        {
            _ended.TryAdd(orderId, DateTimeOffset.UtcNow);
            return _ended[orderId];
        }
    }

    public Task OpenAsync(OrderId orderId, AccountId accountId, Money amount, DateTimeOffset deadline, CancellationToken ct)
    {
        lock (_lock) _opened[orderId.Value] = (accountId.Value, amount.Value, deadline);
        return Task.CompletedTask;
    }

    public Task<DateTimeOffset?> CloseAsync(OrderId orderId, CancellationToken ct)
    {
        lock (_lock)
        {
            _ended.TryAdd(orderId.Value, null);
            return Task.FromResult(_ended[orderId.Value]);
        }
    }

    public Task RefundAsync(OrderId orderId, CancellationToken ct)
    {
        _refunds.Enqueue(orderId.Value);
        return Task.CompletedTask;
    }
}

public static class PaymentHelpers
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Pays the Order, and tells the shop as Dapr does.</summary>
    public static async Task PayAsync(this ApiFixture app, Guid orderId)
    {
        var paidAt = app.Payment.Pay(orderId).ShouldNotBeNull();
        (await app.DeliverPaymentAsync(orderId, paidAt)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    public static Task<HttpResponseMessage> DeliverPaymentAsync(this ApiFixture app, Guid orderId, DateTimeOffset paidAt) =>
        app.DeliverAsync(new { data = new { eventId = $"payment-succeeded:{orderId}", orderId, amount = 1, paidAt } }, ApiFixture.DaprToken);

    /// <summary>What a Dapr sidecar posts, with the token it proves itself by.</summary>
    public static Task<HttpResponseMessage> DeliverAsync(this ApiFixture app, object cloudEvent, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, PaymentSucceededSubscriber.Route) { Content = JsonContent.Create(cloudEvent) };
        if (token is not null) request.Headers.Add("dapr-api-token", token);
        return app.Client.SendAsync(request, Ct);
    }
}
