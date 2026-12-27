using System.Net;
using System.Net.Http.Json;
using MicroCommerce.ApiService.Features.Buying;
using MicroCommerce.ApiService.Features.Catalog.FlashSales;
using MicroCommerce.ApiService.Features.Catalog.Moderation;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Temporalio.Client;

namespace MicroCommerce.FunctionalTests.Features;

/// <summary>The integration events that Notifications are made from (019 contracts/events.md), up to the message broker.</summary>
public class AnnouncementTests(ApiFixture app) : TestBase<ApiFixture>
{
    private const string FlashSaleRoute = "/dapr/events/flash-sale-started";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Started(Guid AttemptId);

    [Fact]
    public async Task A_paid_checkout_is_announced_once_to_its_buyer()
    {
        var (actor, buyer, checkout) = await PlacedAsync();

        await PayAsync(buyer, checkout.Id);

        var paid = await PublishedAsync<CheckoutPaidV1>(e => e.CheckoutId == checkout.Id);
        (paid.AccountId, paid.Total, paid.EventId).ShouldBe((Guid.Parse(actor.Subject), checkout.Total, $"checkout-paid:{checkout.Id}"));
        Published<CheckoutExpiredV1>().ShouldNotContain(e => e.CheckoutId == checkout.Id);
    }

    [Fact]
    public async Task An_expired_checkout_and_the_refund_of_its_late_payment_are_announced()
    {
        var (actor, buyer, checkout) = await PlacedAsync();
        var attempt = await StartAsync(buyer, checkout.Id);
        var workflow = app.Services.GetRequiredService<ITemporalClient>()
            .GetWorkflowHandle<CheckoutWorkflow>(CheckoutWorkflow.WorkflowId(CheckoutId.From(checkout.Id)));

        await workflow.SignalAsync(wf => wf.PaymentWindowElapsedAsync());
        (await PublishedAsync<CheckoutExpiredV1>(e => e.CheckoutId == checkout.Id)).AccountId.ShouldBe(Guid.Parse(actor.Subject));
        await ApproveAsync(attempt);

        var refund = await PublishedAsync<RefundCompletedV1>(e => e.CheckoutId == checkout.Id);
        (refund.AccountId, refund.Amount).ShouldBe((Guid.Parse(actor.Subject), checkout.Total));
    }

    [Fact]
    public async Task A_removed_product_is_announced_once_to_the_merchants_owner()
    {
        var (merchant, _, owner) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync();
        var platform = app.ClientFor(TestActor.PlatformOperator());

        (await platform.PostAsync($"/api/ops/products/{product.Id}/remove", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var removed = await PublishedAsync<ProductRemovedV1>(e => e.ProductId == product.Id);
        (removed.AccountId, removed.ProductName).ShouldBe((Guid.Parse(owner.Subject), product.Name));

        // Removing it again is allowed, and announces at most the same event.
        (await platform.PostAsync($"/api/ops/products/{product.Id}/remove", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        Published<ProductRemovedV1>().Where(e => e.ProductId == product.Id).Select(e => e.EventId).Distinct().ShouldHaveSingleItem();
    }

    [Fact]
    public async Task A_flash_sale_is_announced_when_it_starts_and_reaches_the_accounts_with_its_variants_in_their_cart()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var (onSale, other) = (await merchant.PublishedAsync(price: 100_000), await merchant.PublishedAsync(price: 100_000));
        var (interested, uninterested) = (TestActor.Buyer(), TestActor.Buyer());
        await app.ClientFor(interested).AddedToCartAsync(onSale.Variants[0].Id);
        await app.ClientFor(interested).AddedToCartAsync(other.Variants[0].Id);
        await app.ClientFor(uninterested).AddedToCartAsync(other.Variants[0].Id);
        var startsAt = DateTimeOffset.UtcNow.AddSeconds(2);

        (await merchant.PostAsJsonAsync("/api/merchant/flash-sales", new
        {
            startsAt,
            endsAt = startsAt.AddHours(1),
            offers = new[] { new { variantId = onSale.Variants[0].Id, price = 60_000, units = 5 } },
        }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Created);
        Published<FlashSaleStartedV1>().ShouldNotContain(e => e.Offers.Any(o => o.ProductId == onSale.Id));

        var started = await PublishedAsync<FlashSaleStartedV1>(e => e.Offers.Any(o => o.ProductId == onSale.Id));
        DateTimeOffset.UtcNow.ShouldBeGreaterThanOrEqualTo(startsAt);
        started.Offers.ShouldHaveSingleItem().Price.ShouldBe(60_000);

        (await DeliverAsync(started, app.DaprApiToken)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var told = await PublishedAsync<CartFlashSaleStartedV1>(e => e.FlashSaleId == started.FlashSaleId);
        (told.AccountId, told.ProductNames.Single()).ShouldBe((Guid.Parse(interested.Subject), onSale.Name));
        Published<CartFlashSaleStartedV1>().Count(e => e.FlashSaleId == started.FlashSaleId).ShouldBe(1);
    }

    [Fact]
    public async Task Only_the_sidecar_can_say_that_a_flash_sale_started()
    {
        var started = new FlashSaleStartedV1("x", Guid.NewGuid(), DateTimeOffset.UtcNow.AddHours(1), [new(Guid.NewGuid(), Guid.NewGuid(), "Mug", 1)]);

        (await DeliverAsync(started, null)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await DeliverAsync(null, app.DaprApiToken)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    private async Task<(TestActor Actor, HttpClient Buyer, CheckoutDto Checkout)> PlacedAsync()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync();
        var actor = TestActor.Buyer();
        var buyer = app.ClientFor(actor);
        await buyer.AddedToCartAsync(product.Variants[0].Id);
        return (actor, buyer, await buyer.PlacedAsync());
    }

    private async Task PayAsync(HttpClient buyer, Guid checkoutId) => await ApproveAsync(await StartAsync(buyer, checkoutId));

    private static async Task<Guid> StartAsync(HttpClient buyer, Guid checkoutId)
    {
        var response = await buyer.PostAsync($"/api/checkouts/{checkoutId}/payment-attempts", null, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<Started>(Ct))!.AttemptId;
    }

    private async Task ApproveAsync(Guid attemptId) =>
        (await app.Client.PostAsJsonAsync($"/api/simulated-provider/payments/{attemptId}/decision", new { approve = true, delaySeconds = 0, times = 1 }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);

    private Task<HttpResponseMessage> DeliverAsync(FlashSaleStartedV1? data, string? token) => app.CreateClient(c =>
    {
        if (token is not null) c.DefaultRequestHeaders.Add("dapr-api-token", token);
    }).PostAsJsonAsync(FlashSaleRoute, new { data }, Ct);

    private List<T> Published<T>() => [.. app.Publisher.ReceivedCalls().Select(c => c.GetArguments()[1]).OfType<T>()];

    private async Task<T> PublishedAsync<T>(Func<T, bool> match)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        while (true)
        {
            var found = Published<T>().Where(match).ToList();
            if (found.Count > 0) return found[0];
            await Task.Delay(100, timeout.Token);
        }
    }
}
