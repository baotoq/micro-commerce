using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using MicroCommerce.ApiService.Features.Buying;
using MicroCommerce.ApiService.Features.Buying.Payments;
using MicroCommerce.ApiService.Features.SimulatedProvider;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Temporalio.Client;

namespace MicroCommerce.FunctionalTests.Features.Buying;

/// <summary>
/// Paying an Order with the simulated provider, whose confirmations arrive over HTTP like a real one's (009).
/// </summary>
public class PaymentEndpointsTests(ApiFixture app) : TestBase<ApiFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Started(Guid AttemptId, string RedirectUrl);

    private sealed record ProviderPayment(Guid AttemptId, long Amount, string ReturnPath, string Status);

    private sealed record AdminRefund(Guid Id, Guid OrderId, Guid AttemptId, long Amount, long OrderTotal, string Cause, DateTimeOffset? CompletedAt);

    // US1 #1, #2 and #3: nothing but the provider's confirmation is involved.
    [Fact]
    public async Task An_approved_payment_pays_the_order_and_takes_the_units_out_of_stock()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync(price: 100_000, stock: 5);
        var (buyer, order) = await PlacedAsync(product, 2);

        var started = await StartedAsync(buyer, order.Id);
        started.RedirectUrl.ShouldBe($"/simulated-provider/{started.AttemptId}");
        (await ProviderPaymentAsync(started.AttemptId))
            .ShouldBe(new ProviderPayment(started.AttemptId, 230_000, $"/orders/{order.Id}", "Open"));
        (await buyer.OrderAsync(order.Id)).Attempts.Single().Status.ShouldBe("InProgress");
        await DecideAsync(started.AttemptId, approve: true);

        var paid = await UntilAsync(buyer, order.Id, c => c.Status == "Paid");
        paid.PaidAt.ShouldNotBeNull();
        paid.Attempts.Single().Status.ShouldBe("Succeeded");
        paid.Refunds.ShouldBeEmpty();

        // The workflow ends by consuming the stock, so it doesn't cancel the Order later.
        await WorkflowOf(order.Id).GetResultAsync().WaitAsync(TimeSpan.FromSeconds(30), Ct);
        var current = await admin.ProductAsync(product.Id);
        (current.Stock, current.Reserved).ShouldBe((3, 0));
        (await buyer.AvailabilityAsync(product)).ShouldBe(3);

        await ShouldConflictAsync(await StartAsync(buyer, order.Id), "order-paid");
        await ShouldConflictAsync(await SendDecisionAsync(started.AttemptId, true), "simulated-payment-decided");
    }

    // US1 #4
    [Fact]
    public async Task Only_the_buyer_can_pay_a_order()
    {
        var (_, order) = await PlacedAsync();

        (await StartAsync(app.ClientFor(TestActor.Buyer()), order.Id)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await StartAsync(app.Client, order.Id)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    // US2, independent test
    [Fact]
    public async Task Two_declines_and_an_approval_are_three_attempts_and_one_payment()
    {
        var (buyer, order) = await PlacedAsync();
        // Read back, because PostgreSQL keeps fewer digits of a second than the placement answers.
        var expiresAt = (await buyer.OrderAsync(order.Id)).ExpiresAt;
        for (var i = 1; i <= 2; i++)
        {
            await DecideAsync((await StartedAsync(buyer, order.Id)).AttemptId, approve: false);
            var declined = await UntilAsync(buyer, order.Id, c => c.Attempts.Count(a => a.Status == "Failed") == i);
            (declined.Status, declined.ExpiresAt).ShouldBe(("AwaitingPayment", expiresAt));
        }

        await DecideAsync((await StartedAsync(buyer, order.Id)).AttemptId, approve: true);

        var paid = await UntilAsync(buyer, order.Id, c => c.Status == "Paid");
        paid.Attempts.Select(a => a.Status).ShouldBe(["Failed", "Failed", "Succeeded"]);
    }

    // US2 #2 and US3 #2
    [Fact]
    public async Task An_abandoned_attempt_can_still_pay_and_the_second_payment_is_refunded()
    {
        var (buyer, order) = await PlacedAsync();
        var first = await StartedAsync(buyer, order.Id);
        var second = await StartedAsync(buyer, order.Id);
        (await buyer.OrderAsync(order.Id)).Attempts.Select(a => a.Status).ShouldBe(["Abandoned", "InProgress"]);

        await DecideAsync(first.AttemptId, approve: true);
        await UntilAsync(buyer, order.Id, c => c.Status == "Paid");
        await DecideAsync(second.AttemptId, approve: true);

        var refunded = await UntilAsync(buyer, order.Id, c => c.Refunds.Any(r => r.CompletedAt is not null));
        refunded.Status.ShouldBe("Paid");
        refunded.Attempts.Select(a => a.Status).ShouldBe(["Succeeded", "Abandoned"]);
        var refund = refunded.Refunds.ShouldHaveSingleItem();
        (refund.Amount, refund.Cause).ShouldBe((order.Total, "AlreadyPaid"));
        (await RefundedByProviderAsync(refund.Id)).ShouldBe(order.Total);
    }

    // US3 #1 and #3, SC-004. The provider pays but reports a failure twice, so the same Refund is asked for three times.
    [Fact]
    public async Task Money_for_a_cancelled_order_is_refunded_once_even_if_the_provider_fails_at_first()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync(stock: 1);
        var (buyer, order) = await PlacedAsync(product);
        var started = await StartedAsync(buyer, order.Id);
        app.PaymentFaults.FailRefunds(started.AttemptId, times: 2);
        await CancelAsync(order.Id);

        await DecideAsync(started.AttemptId, approve: true, times: 3);

        var cancelled = await UntilAsync(buyer, order.Id, c => c.Refunds.Any(r => r.CompletedAt is not null));
        (cancelled.Status, cancelled.PaidAt).ShouldBe(("Cancelled", null));
        var refund = cancelled.Refunds.ShouldHaveSingleItem();
        (refund.Amount, refund.Cause).ShouldBe((order.Total, "OrderCancelled"));
        (await RefundedByProviderAsync(refund.Id)).ShouldBe(order.Total);
        (await buyer.AvailabilityAsync(product)).ShouldBe(1);
        await ShouldConflictAsync(await StartAsync(buyer, order.Id), "order-cancelled");
    }

    [Fact]
    public async Task A_wrong_amount_is_refunded_and_shown_to_admins()
    {
        var (buyer, order) = await PlacedAsync();
        var started = await StartedAsync(buyer, order.Id);

        (await ConfirmAsync(new PaymentConfirmation(started.AttemptId, PaymentResult.Approved, 5))).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var refunded = await UntilAsync(buyer, order.Id, c => c.Refunds.Any(r => r.CompletedAt is not null));
        refunded.Status.ShouldBe("AwaitingPayment");
        refunded.Attempts.Single().Status.ShouldBe("Failed");

        var refunds = (await app.ClientFor(TestActor.Admin()).GetFromJsonAsync<PageDto<AdminRefund>>("/api/admin/refunds?pageSize=100", Ct))!;
        var refund = refunds.Items.Single(r => r.OrderId == order.Id);
        (refund.AttemptId, refund.Amount, refund.OrderTotal, refund.Cause).ShouldBe((started.AttemptId, 5, order.Total, "WrongAmount"));
        refund.CompletedAt.ShouldNotBeNull();
        (await buyer.GetAsync("/api/admin/refunds", Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await app.Client.GetAsync("/api/admin/refunds", Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Repeated_and_out_of_order_confirmations_count_once()
    {
        var (buyer, order) = await PlacedAsync();
        var started = await StartedAsync(buyer, order.Id);
        var approved = new PaymentConfirmation(started.AttemptId, PaymentResult.Approved, order.Total);

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => ConfirmAsync(approved)));
        responses.ShouldAllBe(r => r.StatusCode == HttpStatusCode.NoContent);
        (await ConfirmAsync(approved with { Result = PaymentResult.Declined })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var paid = await buyer.OrderAsync(order.Id);
        (paid.Status, paid.Attempts.Single().Status).ShouldBe(("Paid", "Succeeded"));
        paid.Refunds.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_confirmation_that_is_not_the_providers_changes_nothing()
    {
        var (buyer, order) = await PlacedAsync();
        var started = await StartedAsync(buyer, order.Id);
        var approved = new PaymentConfirmation(started.AttemptId, PaymentResult.Approved, order.Total);

        (await ConfirmAsync(approved, key: "guessed")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await app.Client.PostAsync("/api/payments/confirmations", new StringContent(JsonSerializer.Serialize(approved)), Ct))
            .StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await ConfirmAsync("{}")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ConfirmAsync("not json")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ConfirmAsync(approved with { AttemptId = Guid.NewGuid() })).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        (await buyer.OrderAsync(order.Id)).Status.ShouldBe("AwaitingPayment");
    }

    [Fact]
    public async Task An_unreachable_provider_leaves_the_order_unchanged()
    {
        var (buyer, order) = await PlacedAsync();
        app.PaymentFaults.FailNextStart(order.Id);

        var response = await StartAsync(buyer, order.Id);

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        (await response.ProblemAsync()).Type.ShouldBe("payment-unavailable");
        (await buyer.OrderAsync(order.Id)).Attempts.ShouldBeEmpty();
        await StartedAsync(buyer, order.Id);
    }

    // Edge case: exactly one of the two wins, and the stock follows it.
    [Fact]
    public async Task Paying_and_cancelling_at_the_same_moment_has_one_outcome()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync(stock: 20);
        var placed = await Task.WhenAll(Enumerable.Range(0, 20).Select(async _ =>
        {
            var (buyer, order) = await PlacedAsync(product);
            return (buyer, order, (await StartedAsync(buyer, order.Id)).AttemptId);
        }));

        await Task.WhenAll(placed.SelectMany(p => new[]
        {
            CancelAsync(p.order.Id),
            ConfirmAsync(new PaymentConfirmation(p.AttemptId, PaymentResult.Approved, p.order.Total)),
        }));

        var outcomes = await Task.WhenAll(placed.Select(p => UntilAsync(p.buyer, p.order.Id, c => c.Status == "Paid" || c.Refunds.Any(r => r.CompletedAt is not null))));
        outcomes.ShouldAllBe(c => c.Status == "Paid" ? c.Refunds.Count == 0 : c.Status == "Cancelled" && c.Refunds.Count == 1);
        var current = await admin.ProductAsync(product.Id);
        (current.Stock, current.Reserved).ShouldBe((20 - outcomes.Count(c => c.Status == "Paid"), 0));
    }

    // SC-003 with fewer Orders; the explicit test below has the full number.
    [Fact]
    public Task Money_received_equals_paid_totals_plus_refunds() => ReconcileAsync(40);

    [Fact(Explicit = true)]
    public Task Money_received_equals_paid_totals_plus_refunds_for_1000_orders() => ReconcileAsync(1000);

    private async Task ReconcileAsync(int count)
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync(price: 10_000, stock: count);
        // Drawn first, so that the mix doesn't depend on which Order is quicker.
        var plans = Enumerable.Range(0, count)
            .Select(_ => (Cancel: RandomNumberGenerator.GetInt32(3) == 0, Attempts: Enumerable.Range(0, RandomNumberGenerator.GetInt32(1, 4))
                .Select(_ => (Approve: RandomNumberGenerator.GetInt32(3) > 0, Delay: RandomNumberGenerator.GetInt32(3), Times: RandomNumberGenerator.GetInt32(1, 4))).ToList()))
            .ToList();

        long received = 0;
        var results = new OrderDto[count];
        await Parallel.ForAsync(0, count, new ParallelOptions { MaxDegreeOfParallelism = 16, CancellationToken = Ct }, async (i, _) =>
        {
            var (buyer, order) = await PlacedAsync(product);
            var attempts = new List<Guid>();
            foreach (var _1 in plans[i].Attempts) attempts.Add((await StartedAsync(buyer, order.Id)).AttemptId);
            if (plans[i].Cancel) await CancelAsync(order.Id);
            for (var a = 0; a < attempts.Count; a++)
            {
                var (approve, delay, times) = plans[i].Attempts[a];
                await DecideAsync(attempts[a], approve, delay, times);
            }

            foreach (var attempt in attempts)
            {
                await app.Services.GetRequiredService<ITemporalClient>()
                    .GetWorkflowHandle<SimulatedPaymentWorkflow>(SimulatedPaymentWorkflow.WorkflowId(attempt))
                    .GetResultAsync().WaitAsync(TimeSpan.FromSeconds(60), Ct);
                var payment = await ProviderPaymentAsync(attempt);
                if (payment.Status == "Approved") Interlocked.Add(ref received, payment.Amount);
            }

            results[i] = await UntilAsync(buyer, order.Id, c => c.Refunds.All(r => r.CompletedAt is not null));
        });

        var paid = results.Where(c => c.Status == "Paid").Sum(c => c.Total);
        long refunded = 0;
        foreach (var refund in results.SelectMany(c => c.Refunds)) refunded += await RefundedByProviderAsync(refund.Id);
        paid.ShouldBeGreaterThan(0);
        refunded.ShouldBeGreaterThan(0);
        received.ShouldBe(paid + refunded);
    }

    private async Task<(HttpClient Buyer, OrderDto Order)> PlacedAsync(AdminProductDto? product = null, int quantity = 1)
    {
        product ??= await app.NewAdmin().PublishedAsync();
        var buyer = app.ClientFor(TestActor.Buyer());
        await buyer.AddedToCartAsync(product.Id, quantity);
        return (buyer, await buyer.PlacedAsync());
    }

    private static Task<HttpResponseMessage> StartAsync(HttpClient buyer, Guid orderId) =>
        buyer.PostAsync($"/api/orders/{orderId}/payment-attempts", null, Ct);

    private static async Task<Started> StartedAsync(HttpClient buyer, Guid orderId)
    {
        var response = await StartAsync(buyer, orderId);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<Started>(Ct))!;
    }

    private async Task<ProviderPayment> ProviderPaymentAsync(Guid attemptId) =>
        (await app.Client.GetFromJsonAsync<ProviderPayment>($"/api/simulated-provider/payments/{attemptId}", Ct))!;

    private Task<HttpResponseMessage> SendDecisionAsync(Guid attemptId, bool approve, int delaySeconds = 0, int times = 1) =>
        app.Client.PostAsJsonAsync($"/api/simulated-provider/payments/{attemptId}/decision", new { approve, delaySeconds, times }, Ct);

    private async Task DecideAsync(Guid attemptId, bool approve, int delaySeconds = 0, int times = 1)
    {
        var response = await SendDecisionAsync(attemptId, approve, delaySeconds, times);
        response.StatusCode.ShouldBe(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync(Ct));
    }

    private Task<HttpResponseMessage> ConfirmAsync(PaymentConfirmation confirmation, string? key = null) => app.ConfirmAsync(confirmation, key);

    private Task<HttpResponseMessage> ConfirmAsync(string body) => app.ConfirmAsync(body);

    private WorkflowHandle<OrderWorkflow> WorkflowOf(Guid orderId) => app.Services.GetRequiredService<ITemporalClient>()
        .GetWorkflowHandle<OrderWorkflow>(OrderWorkflow.WorkflowId(OrderId.From(orderId)));

    /// <summary>Ends the wait as the timer would, then waits for the workflow to finish.</summary>
    private async Task CancelAsync(Guid orderId)
    {
        var handle = WorkflowOf(orderId);
        await handle.SignalAsync(wf => wf.PaymentWindowElapsedAsync());
        await handle.GetResultAsync().WaitAsync(TimeSpan.FromSeconds(30), Ct);
    }

    /// <summary>What the provider's own books say about a Refund.</summary>
    private Task<long> RefundedByProviderAsync(Guid refundId) => app.Services.GetRequiredService<ITemporalClient>()
        .GetWorkflowHandle(SimulatedRefundWorkflow.WorkflowId(refundId)).GetResultAsync<long>();

    private static async Task<OrderDto> UntilAsync(HttpClient buyer, Guid orderId, Func<OrderDto, bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            var order = await buyer.OrderAsync(orderId);
            if (condition(order)) return order;
            DateTime.UtcNow.ShouldBeLessThan(deadline, $"The Order never got there: {order}");
            await Task.Delay(100, Ct);
        }
    }

    private static async Task ShouldConflictAsync(HttpResponseMessage response, string type)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.ProblemAsync()).Type.ShouldBe(type);
    }
}
