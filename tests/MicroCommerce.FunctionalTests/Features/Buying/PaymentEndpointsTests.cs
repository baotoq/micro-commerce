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
/// Paying a Checkout with the simulated provider, whose confirmations arrive over HTTP like a real one's (009).
/// </summary>
public class PaymentEndpointsTests(ApiFixture app) : TestBase<ApiFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Started(Guid AttemptId, string RedirectUrl);

    private sealed record ProviderPayment(Guid AttemptId, long Amount, string ReturnPath, string Status);

    private sealed record OperatorRefund(Guid Id, Guid CheckoutId, Guid AttemptId, long Amount, long CheckoutTotal, string Cause, DateTimeOffset? CompletedAt);

    // US1 #1, #2 and #3: nothing but the provider's confirmation is involved.
    [Fact]
    public async Task An_approved_payment_pays_the_checkout_and_takes_the_units_out_of_stock()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(price: 100_000, stock: 5);
        var (buyer, checkout) = await PlacedAsync(product, 2);

        var started = await StartedAsync(buyer, checkout.Id);
        started.RedirectUrl.ShouldBe($"/simulated-provider/{started.AttemptId}");
        (await ProviderPaymentAsync(started.AttemptId))
            .ShouldBe(new ProviderPayment(started.AttemptId, 230_000, $"/checkouts/{checkout.Id}", "Open"));
        (await buyer.CheckoutAsync(checkout.Id)).Attempts.Single().Status.ShouldBe("InProgress");
        await DecideAsync(started.AttemptId, approve: true);

        var paid = await UntilAsync(buyer, checkout.Id, c => c.Status == "Paid");
        paid.PaidAt.ShouldNotBeNull();
        paid.Attempts.Single().Status.ShouldBe("Succeeded");
        paid.Refunds.ShouldBeEmpty();

        // The workflow ends by consuming the stock, so it doesn't expire the Checkout later.
        await WorkflowOf(checkout.Id).GetResultAsync().WaitAsync(TimeSpan.FromSeconds(30), Ct);
        var variant = (await merchant.GetOwnProductAsync(product.Id)).Variants[0];
        (variant.Stock, variant.Reserved).ShouldBe((3, 0));
        (await buyer.AvailabilityAsync(product)).ShouldBe(3);

        await ShouldConflictAsync(await StartAsync(buyer, checkout.Id), "checkout-paid");
        await ShouldConflictAsync(await SendDecisionAsync(started.AttemptId, true), "simulated-payment-decided");
    }

    // 022 FR-013
    [Fact]
    public async Task A_checkout_with_a_voucher_is_paid_with_the_total_after_the_discount()
    {
        var (merchant, shop, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(price: 100_000, stock: 5);
        (await merchant.PostAsJsonAsync("/api/merchant/vouchers", new
        {
            code = "MINUS25",
            discountPercent = 25,
            startsAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            endsAt = DateTimeOffset.UtcNow.AddDays(1),
            totalUses = 1,
        }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Created);
        var buyer = app.ClientFor(TestActor.Buyer());
        await buyer.AddedToCartAsync(product.Variants[0].Id, 2);
        var placed = await buyer.PostAsJsonAsync("/api/checkouts", new
        {
            deliveryAddress = BuyingHelpers.Delivery,
            expectedTotal = 180_000,
            vouchers = new[] { new { merchantId = shop.MerchantId, code = "MINUS25" } },
        }, Ct);
        placed.StatusCode.ShouldBe(HttpStatusCode.Created, await placed.Content.ReadAsStringAsync(Ct));
        var checkout = (await placed.Content.ReadFromJsonAsync<CheckoutDto>(Ct))!;

        var started = await StartedAsync(buyer, checkout.Id);
        (await ProviderPaymentAsync(started.AttemptId)).Amount.ShouldBe(180_000);
        await DecideAsync(started.AttemptId, approve: true);

        var paid = await UntilAsync(buyer, checkout.Id, c => c.Status == "Paid");
        (paid.DiscountTotal, paid.Total).ShouldBe((50_000, 180_000));
        paid.Refunds.ShouldBeEmpty();
        // A Paid Checkout keeps its use.
        using var vouchers = JsonDocument.Parse(await merchant.GetStringAsync("/api/merchant/vouchers", Ct));
        vouchers.RootElement.GetProperty("items")[0].GetProperty("used").GetInt32().ShouldBe(1);
    }

    // US1 #4
    [Fact]
    public async Task Only_the_buyer_can_pay_a_checkout()
    {
        var (_, checkout) = await PlacedAsync();

        (await StartAsync(app.ClientFor(TestActor.Buyer()), checkout.Id)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await StartAsync(app.Client, checkout.Id)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    // US2, independent test
    [Fact]
    public async Task Two_declines_and_an_approval_are_three_attempts_and_one_payment()
    {
        var (buyer, checkout) = await PlacedAsync();
        // Read back, because PostgreSQL keeps fewer digits of a second than the placement answers.
        var expiresAt = (await buyer.CheckoutAsync(checkout.Id)).ExpiresAt;
        for (var i = 1; i <= 2; i++)
        {
            await DecideAsync((await StartedAsync(buyer, checkout.Id)).AttemptId, approve: false);
            var declined = await UntilAsync(buyer, checkout.Id, c => c.Attempts.Count(a => a.Status == "Failed") == i);
            (declined.Status, declined.ExpiresAt).ShouldBe(("AwaitingPayment", expiresAt));
        }

        await DecideAsync((await StartedAsync(buyer, checkout.Id)).AttemptId, approve: true);

        var paid = await UntilAsync(buyer, checkout.Id, c => c.Status == "Paid");
        paid.Attempts.Select(a => a.Status).ShouldBe(["Failed", "Failed", "Succeeded"]);
    }

    // US2 #2 and US3 #2
    [Fact]
    public async Task An_abandoned_attempt_can_still_pay_and_the_second_payment_is_refunded()
    {
        var (buyer, checkout) = await PlacedAsync();
        var first = await StartedAsync(buyer, checkout.Id);
        var second = await StartedAsync(buyer, checkout.Id);
        (await buyer.CheckoutAsync(checkout.Id)).Attempts.Select(a => a.Status).ShouldBe(["Abandoned", "InProgress"]);

        await DecideAsync(first.AttemptId, approve: true);
        await UntilAsync(buyer, checkout.Id, c => c.Status == "Paid");
        await DecideAsync(second.AttemptId, approve: true);

        var refunded = await UntilAsync(buyer, checkout.Id, c => c.Refunds.Any(r => r.CompletedAt is not null));
        refunded.Status.ShouldBe("Paid");
        refunded.Attempts.Select(a => a.Status).ShouldBe(["Succeeded", "Abandoned"]);
        var refund = refunded.Refunds.ShouldHaveSingleItem();
        (refund.Amount, refund.Cause).ShouldBe((checkout.Total, "AlreadyPaid"));
        (await RefundedByProviderAsync(refund.Id)).ShouldBe(checkout.Total);
    }

    // US3 #1 and #3, SC-004. The provider pays but reports a failure twice, so the same Refund is asked for three times.
    [Fact]
    public async Task Money_for_an_expired_checkout_is_refunded_once_even_if_the_provider_fails_at_first()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(stock: 1);
        var (buyer, checkout) = await PlacedAsync(product);
        var started = await StartedAsync(buyer, checkout.Id);
        app.PaymentFaults.FailRefunds(started.AttemptId, times: 2);
        await ExpireAsync(checkout.Id);

        await DecideAsync(started.AttemptId, approve: true, times: 3);

        var expired = await UntilAsync(buyer, checkout.Id, c => c.Refunds.Any(r => r.CompletedAt is not null));
        (expired.Status, expired.PaidAt).ShouldBe(("Expired", null));
        var refund = expired.Refunds.ShouldHaveSingleItem();
        (refund.Amount, refund.Cause).ShouldBe((checkout.Total, "CheckoutExpired"));
        (await RefundedByProviderAsync(refund.Id)).ShouldBe(checkout.Total);
        (await buyer.AvailabilityAsync(product)).ShouldBe(1);
        await ShouldConflictAsync(await StartAsync(buyer, checkout.Id), "checkout-expired");
    }

    [Fact]
    public async Task A_wrong_amount_is_refunded_and_shown_to_platform_operators()
    {
        var (buyer, checkout) = await PlacedAsync();
        var started = await StartedAsync(buyer, checkout.Id);

        (await ConfirmAsync(new PaymentConfirmation(started.AttemptId, PaymentResult.Approved, 5))).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var refunded = await UntilAsync(buyer, checkout.Id, c => c.Refunds.Any(r => r.CompletedAt is not null));
        refunded.Status.ShouldBe("AwaitingPayment");
        refunded.Attempts.Single().Status.ShouldBe("Failed");

        var refunds = (await app.ClientFor(TestActor.PlatformOperator()).GetFromJsonAsync<PageDto<OperatorRefund>>("/api/ops/refunds?pageSize=100", Ct))!;
        var refund = refunds.Items.Single(r => r.CheckoutId == checkout.Id);
        (refund.AttemptId, refund.Amount, refund.CheckoutTotal, refund.Cause).ShouldBe((started.AttemptId, 5, checkout.Total, "WrongAmount"));
        refund.CompletedAt.ShouldNotBeNull();
        (await buyer.GetAsync("/api/ops/refunds", Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await app.Client.GetAsync("/api/ops/refunds", Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Repeated_and_out_of_order_confirmations_count_once()
    {
        var (buyer, checkout) = await PlacedAsync();
        var started = await StartedAsync(buyer, checkout.Id);
        var approved = new PaymentConfirmation(started.AttemptId, PaymentResult.Approved, checkout.Total);

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => ConfirmAsync(approved)));
        responses.ShouldAllBe(r => r.StatusCode == HttpStatusCode.NoContent);
        (await ConfirmAsync(approved with { Result = PaymentResult.Declined })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var paid = await buyer.CheckoutAsync(checkout.Id);
        (paid.Status, paid.Attempts.Single().Status).ShouldBe(("Paid", "Succeeded"));
        paid.Refunds.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_confirmation_that_is_not_the_providers_changes_nothing()
    {
        var (buyer, checkout) = await PlacedAsync();
        var started = await StartedAsync(buyer, checkout.Id);
        var approved = new PaymentConfirmation(started.AttemptId, PaymentResult.Approved, checkout.Total);

        (await ConfirmAsync(approved, key: "guessed")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await app.Client.PostAsync("/api/payments/confirmations", new StringContent(JsonSerializer.Serialize(approved)), Ct))
            .StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await ConfirmAsync("{}")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ConfirmAsync("not json")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ConfirmAsync(approved with { AttemptId = Guid.NewGuid() })).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        (await buyer.CheckoutAsync(checkout.Id)).Status.ShouldBe("AwaitingPayment");
    }

    [Fact]
    public async Task An_unreachable_provider_leaves_the_checkout_unchanged()
    {
        var (buyer, checkout) = await PlacedAsync();
        app.PaymentFaults.FailNextStart(checkout.Id);

        var response = await StartAsync(buyer, checkout.Id);

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        (await response.ProblemAsync()).Type.ShouldBe("payment-unavailable");
        (await buyer.CheckoutAsync(checkout.Id)).Attempts.ShouldBeEmpty();
        await StartedAsync(buyer, checkout.Id);
    }

    // Edge case: exactly one of the two wins, and the stock follows it.
    [Fact]
    public async Task Paying_and_expiring_at_the_same_moment_has_one_outcome()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(stock: 20);
        var placed = await Task.WhenAll(Enumerable.Range(0, 20).Select(async _ =>
        {
            var (buyer, checkout) = await PlacedAsync(product);
            return (buyer, checkout, (await StartedAsync(buyer, checkout.Id)).AttemptId);
        }));

        await Task.WhenAll(placed.SelectMany(p => new[]
        {
            ExpireAsync(p.checkout.Id),
            ConfirmAsync(new PaymentConfirmation(p.AttemptId, PaymentResult.Approved, p.checkout.Total)),
        }));

        var outcomes = await Task.WhenAll(placed.Select(p => UntilAsync(p.buyer, p.checkout.Id, c => c.Status == "Paid" || c.Refunds.Any(r => r.CompletedAt is not null))));
        outcomes.ShouldAllBe(c => c.Status == "Paid" ? c.Refunds.Count == 0 : c.Status == "Expired" && c.Refunds.Count == 1);
        var variant = (await merchant.GetOwnProductAsync(product.Id)).Variants[0];
        (variant.Stock, variant.Reserved).ShouldBe((20 - outcomes.Count(c => c.Status == "Paid"), 0));
    }

    // SC-003 with fewer Checkouts; the explicit test below has the full number.
    [Fact]
    public Task Money_received_equals_paid_totals_plus_refunds() => ReconcileAsync(40);

    [Fact(Explicit = true)]
    public Task Money_received_equals_paid_totals_plus_refunds_for_1000_checkouts() => ReconcileAsync(1000);

    private async Task ReconcileAsync(int count)
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(price: 10_000, stock: count);
        // Drawn first, so that the mix doesn't depend on which Checkout is quicker.
        var plans = Enumerable.Range(0, count)
            .Select(_ => (Expire: RandomNumberGenerator.GetInt32(3) == 0, Attempts: Enumerable.Range(0, RandomNumberGenerator.GetInt32(1, 4))
                .Select(_ => (Approve: RandomNumberGenerator.GetInt32(3) > 0, Delay: RandomNumberGenerator.GetInt32(3), Times: RandomNumberGenerator.GetInt32(1, 4))).ToList()))
            .ToList();

        long received = 0;
        var results = new CheckoutDto[count];
        await Parallel.ForAsync(0, count, new ParallelOptions { MaxDegreeOfParallelism = 16, CancellationToken = Ct }, async (i, _) =>
        {
            var (buyer, checkout) = await PlacedAsync(product);
            var attempts = new List<Guid>();
            foreach (var _1 in plans[i].Attempts) attempts.Add((await StartedAsync(buyer, checkout.Id)).AttemptId);
            if (plans[i].Expire) await ExpireAsync(checkout.Id);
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

            results[i] = await UntilAsync(buyer, checkout.Id, c => c.Refunds.All(r => r.CompletedAt is not null));
        });

        var paid = results.Where(c => c.Status == "Paid").Sum(c => c.Total);
        long refunded = 0;
        foreach (var refund in results.SelectMany(c => c.Refunds)) refunded += await RefundedByProviderAsync(refund.Id);
        paid.ShouldBeGreaterThan(0);
        refunded.ShouldBeGreaterThan(0);
        received.ShouldBe(paid + refunded);
    }

    private async Task<(HttpClient Buyer, CheckoutDto Checkout)> PlacedAsync(MerchantProductDto? product = null, int quantity = 1)
    {
        product ??= await (await app.NewMerchantAsync()).Client.PublishedAsync();
        var buyer = app.ClientFor(TestActor.Buyer());
        await buyer.AddedToCartAsync(product.Variants[0].Id, quantity);
        return (buyer, await buyer.PlacedAsync());
    }

    private static Task<HttpResponseMessage> StartAsync(HttpClient buyer, Guid checkoutId) =>
        buyer.PostAsync($"/api/checkouts/{checkoutId}/payment-attempts", null, Ct);

    private static async Task<Started> StartedAsync(HttpClient buyer, Guid checkoutId)
    {
        var response = await StartAsync(buyer, checkoutId);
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

    private Task<HttpResponseMessage> ConfirmAsync(PaymentConfirmation confirmation, string? key = null) =>
        ConfirmAsync(JsonSerializer.Serialize(confirmation, JsonSerializerOptions.Web), key);

    private Task<HttpResponseMessage> ConfirmAsync(string body, string? key = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/payments/confirmations") { Content = new StringContent(body) };
        request.Headers.Add(ConfirmationSignature.Header, ConfirmationSignature.Sign(body, key ?? ApiFixture.PaymentConfirmationKey));
        return app.Client.SendAsync(request, Ct);
    }

    private WorkflowHandle<CheckoutWorkflow> WorkflowOf(Guid checkoutId) => app.Services.GetRequiredService<ITemporalClient>()
        .GetWorkflowHandle<CheckoutWorkflow>(CheckoutWorkflow.WorkflowId(CheckoutId.From(checkoutId)));

    /// <summary>Ends the wait as the timer would, then waits for the workflow to finish.</summary>
    private async Task ExpireAsync(Guid checkoutId)
    {
        var handle = WorkflowOf(checkoutId);
        await handle.SignalAsync(wf => wf.PaymentWindowElapsedAsync());
        await handle.GetResultAsync().WaitAsync(TimeSpan.FromSeconds(30), Ct);
    }

    /// <summary>What the provider's own books say about a Refund.</summary>
    private Task<long> RefundedByProviderAsync(Guid refundId) => app.Services.GetRequiredService<ITemporalClient>()
        .GetWorkflowHandle(SimulatedRefundWorkflow.WorkflowId(refundId)).GetResultAsync<long>();

    private static async Task<CheckoutDto> UntilAsync(HttpClient buyer, Guid checkoutId, Func<CheckoutDto, bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            var checkout = await buyer.CheckoutAsync(checkoutId);
            if (condition(checkout)) return checkout;
            DateTime.UtcNow.ShouldBeLessThan(deadline, $"The Checkout never got there: {checkout}");
            await Task.Delay(100, Ct);
        }
    }

    private static async Task ShouldConflictAsync(HttpResponseMessage response, string type)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.ProblemAsync()).Type.ShouldBe(type);
    }
}
