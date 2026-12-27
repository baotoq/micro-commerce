using System.Net;
using System.Net.Http.Json;
using System.Net.ServerSentEvents;
using System.Text.Json;
using MicroCommerce.ApiService.Features.Buying;
using MicroCommerce.ApiService.Features.Catalog;
using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Temporalio.Client;

namespace MicroCommerce.FunctionalTests.Features.Catalog;

/// <summary>Flash Sales end to end: scheduling, prices everywhere, limits, races and the live stream (022 User Story 3).</summary>
public class FlashSaleTests(ApiFixture app) : TestBase<ApiFixture>
{
    private sealed record OfferDto(Guid VariantId, Guid? ProductId, string? ProductName, long Price, int Units, int Sold);

    private sealed record FlashSaleDto(Guid Id, string Status, DateTimeOffset StartsAt, DateTimeOffset EndsAt, int? LimitPerAccount, List<OfferDto> Offers);

    private sealed record LiveDto(DateTimeOffset ServerTime, List<MarketplaceVariantDto> Variants);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient NewBuyer() => app.ClientFor(TestActor.Buyer());

    [Fact]
    public async Task A_running_flash_sale_sets_the_price_everywhere()
    {
        var (merchant, shop, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(price: 100_000, stock: 50);

        var sale = await ScheduledAsync(merchant, product, price: 60_000, units: 10);

        (sale.Status, sale.Offers.Single().Sold, sale.Offers.Single().ProductName).ShouldBe(("Running", 0, product.Name));
        var variant = await VariantAsync(product);
        (variant.Price, variant.Availability).ShouldBe((60_000, 50));
        (variant.FlashSale!.NormalPrice, variant.FlashSale.Remaining).ShouldBe((100_000, 10));
        var card = (await app.Client.BrowseAsync($"shopId={shop.MerchantId}")).Items.Single();
        (card.MinPrice, card.MaxPrice, card.OnFlashSale).ShouldBe((60_000, 60_000, true));
        (await NewBuyer().AddedToCartAsync(product.Variants[0].Id)).Lines.Single().UnitPrice.ShouldBe(60_000);
        // The Merchant keeps seeing its own price.
        (await merchant.GetOwnProductAsync(product.Id)).Variants[0].Price.ShouldBe(100_000);
    }

    [Fact]
    public async Task It_starts_and_ends_on_time_without_any_action_and_a_placed_checkout_keeps_its_price()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(price: 100_000, stock: 50);
        var start = DateTimeOffset.UtcNow.AddSeconds(2);
        (await ScheduledAsync(merchant, product, 60_000, 10, start, start.AddSeconds(10))).Status.ShouldBe("Scheduled");
        (await VariantAsync(product)).FlashSale.ShouldBeNull();
        var (early, late) = (NewBuyer(), NewBuyer());

        await EventuallyAsync(async () => (await VariantAsync(product)).Price == 60_000, start.AddSeconds(3));
        await early.AddedToCartAsync(product.Variants[0].Id);
        var checkout = await early.PlacedAsync();
        var seen = await late.AddedToCartAsync(product.Variants[0].Id);
        await EventuallyAsync(async () => (await VariantAsync(product)).Price == 100_000, start.AddSeconds(15));

        var refused = await late.PlaceAsync(seen.Total);
        refused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await refused.ProblemAsync()).Type.ShouldBe("checkout-total-changed");
        (await late.CartAsync()).Total.ShouldBe(130_000);
        (await early.GetFromJsonAsync<CheckoutDto>($"/api/checkouts/{checkout.Id}", Ct))!.ItemsTotal.ShouldBe(60_000);
        (await merchant.GetFromJsonAsync<PageDto<FlashSaleDto>>("/api/merchant/flash-sales", Ct))!.Items.Single().Status.ShouldBe("Ended");
    }

    [Fact]
    public async Task A_hundred_buyers_racing_for_ten_units_buy_exactly_ten_and_the_next_pays_the_normal_price()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(price: 100_000, stock: 1_000);
        await ScheduledAsync(merchant, product, price: 60_000, units: 10);
        var buyers = Enumerable.Range(0, 100).Select(_ => NewBuyer()).ToList();
        await Task.WhenAll(buyers.Select(b => b.AddedToCartAsync(product.Variants[0].Id)));

        var responses = await Task.WhenAll(buyers.Select(b => b.PlaceAsync(90_000)));

        responses.Count(r => r.StatusCode == HttpStatusCode.Created).ShouldBe(10);
        responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).ShouldBe(90);
        var variant = await VariantAsync(product);
        (variant.Price, variant.Availability, variant.FlashSale).ShouldBe((100_000, 990, null));
        (await merchant.GetFromJsonAsync<PageDto<FlashSaleDto>>("/api/merchant/flash-sales", Ct))!.Items.Single().Offers.Single().Sold.ShouldBe(10);

        var next = NewBuyer();
        await next.AddedToCartAsync(product.Variants[0].Id);
        (await next.PlacedAsync()).ItemsTotal.ShouldBe(100_000);
    }

    [Fact]
    public async Task An_expired_checkout_gives_its_units_back()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(price: 100_000);
        await ScheduledAsync(merchant, product, price: 60_000, units: 2);
        var buyer = NewBuyer();
        await buyer.AddedToCartAsync(product.Variants[0].Id, 2);
        var checkout = await buyer.PlacedAsync();
        (await VariantAsync(product)).FlashSale.ShouldBeNull();

        var handle = app.Services.GetRequiredService<ITemporalClient>()
            .GetWorkflowHandle<CheckoutWorkflow>(CheckoutWorkflow.WorkflowId(CheckoutId.From(checkout.Id)));
        await handle.SignalAsync(wf => wf.PaymentWindowElapsedAsync());
        await handle.GetResultAsync().WaitAsync(TimeSpan.FromSeconds(30), Ct);

        (await VariantAsync(product)).FlashSale!.Remaining.ShouldBe(2);
    }

    [Fact]
    public async Task Paid_units_stay_sold_and_stay_on_the_accounts_limit()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(price: 100_000, stock: 50);
        await ScheduledAsync(merchant, product, price: 60_000, units: 5, limitPerAccount: 2);
        var buyer = NewBuyer();
        await buyer.AddedToCartAsync(product.Variants[0].Id, 2);
        var checkout = await buyer.PlacedAsync();

        using (var scope = app.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<IStockReservations>().ConsumeAsync(CheckoutId.From(checkout.Id), Ct);

        var variant = await VariantAsync(product);
        (variant.Availability, variant.FlashSale!.Remaining).ShouldBe((48, 3));
        (await merchant.GetFromJsonAsync<PageDto<FlashSaleDto>>("/api/merchant/flash-sales", Ct))!.Items.Single().Offers.Single().Sold.ShouldBe(2);
        var other = NewBuyer();
        (await other.AddedToCartAsync(product.Variants[0].Id)).Lines.Single().Reason.ShouldBeNull();
        // The Account that paid has used up its limit.
        using var again = app.Services.CreateScope();
        var offers = await again.ServiceProvider.GetRequiredService<ICatalogLookup>()
            .GetOffersAsync([VariantId.From(product.Variants[0].Id)], await AccountOfAsync(buyer), Ct);
        offers.Values.Single().FlashSale!.CanBuy.ShouldBe(0);
    }

    private static async Task<AccountId> AccountOfAsync(HttpClient client) =>
        AccountId.From((await client.GetFromJsonAsync<JsonElement>("/api/me", Ct)).GetProperty("accountId").GetGuid());

    [Fact]
    public async Task More_than_what_is_left_or_than_the_limit_per_account_is_refused_not_split()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(price: 100_000, stock: 50);
        await ScheduledAsync(merchant, product, price: 60_000, units: 5, limitPerAccount: 2);
        var buyer = NewBuyer();

        var line = (await buyer.AddedToCartAsync(product.Variants[0].Id, 3)).Lines.Single();
        (line.Reason, line.Availability).ShouldBe(("FlashSaleLimit", 2));
        var refused = await buyer.PlaceAsync(210_000);
        (await refused.LineProblemsAsync()).ShouldBe([new LineProblemDto(product.Variants[0].Id, "FlashSaleLimit", 2)]);

        await buyer.PutAsJsonAsync($"/api/cart/lines/{product.Variants[0].Id}", new { quantity = 2 }, Ct);
        await buyer.PlacedAsync();
        line = (await buyer.AddedToCartAsync(product.Variants[0].Id)).Lines.Single();
        (line.Reason, line.Availability).ShouldBe(("FlashSaleLimit", 0));
        (await NewBuyer().AddedToCartAsync(product.Variants[0].Id)).Lines.Single().Reason.ShouldBeNull();
    }

    [Fact]
    public async Task Flash_sales_of_one_variant_never_overlap_even_when_scheduled_at_once()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(price: 100_000);

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => ScheduleAsync(merchant, product, 60_000, 5)));

        responses.Count(r => r.StatusCode == HttpStatusCode.Created).ShouldBe(1);
        var refused = responses.Where(r => r.StatusCode != HttpStatusCode.Created).ToList();
        refused.ShouldAllBe(r => r.StatusCode == HttpStatusCode.Conflict);
        (await refused[0].ProblemAsync()).Type.ShouldBe("flash-sale-overlap");
    }

    [Fact]
    public async Task Only_own_published_products_below_their_price_can_go_on_sale()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var (other, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(price: 100_000);

        (await ScheduleAsync(other, product, 60_000, 5)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ScheduleAsync(merchant, await merchant.CreateSimpleProductAsync(), 60_000, 5)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ScheduleAsync(merchant, product, 100_000, 5)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await other.GetFromJsonAsync<PageDto<FlashSaleDto>>("/api/merchant/flash-sales", Ct))!.Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task Invalid_fields_are_named()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();

        var response = await merchant.PostAsJsonAsync("/api/merchant/flash-sales", new
        {
            startsAt = DateTimeOffset.UtcNow,
            endsAt = DateTimeOffset.UtcNow.AddDays(8),
            limitPerAccount = 0,
            offers = new[] { new { variantId = Guid.NewGuid(), price = 0, units = 0 } },
        }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.ProblemAsync()).Errors!.Keys.ShouldBe(["endsAt", "limitPerAccount", "offers[0].price", "offers[0].units"], ignoreOrder: true);
    }

    [Fact]
    public async Task The_normal_price_stays_above_the_flash_sale_price_until_it_ends()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(price: 100_000);
        await ScheduledAsync(merchant, product, price: 60_000, units: 5);

        var refused = await EditPriceAsync(60_000);
        refused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await refused.ProblemAsync()).Type.ShouldBe("flash-sale-price");
        (await EditPriceAsync(70_000)).StatusCode.ShouldBe(HttpStatusCode.OK);

        Task<HttpResponseMessage> EditPriceAsync(long price) => merchant.PutAsJsonAsync($"/api/merchant/products/{product.Id}", new
        {
            name = product.Name,
            description = "",
            categoryId = product.CategoryId,
            options = Array.Empty<object>(),
            variants = new[] { ProductHelpers.VariantRequest(price: price) },
            version = product.Version,
        }, Ct);
    }

    [Fact]
    public async Task Viewers_see_what_is_left_live_until_the_product_is_hidden()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(price: 100_000, stock: 50);
        await ScheduledAsync(merchant, product, price: 60_000, units: 10);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        await using var first = WatchAsync(product.Id, timeout.Token).GetAsyncEnumerator(timeout.Token);
        await using var second = WatchAsync(product.Id, timeout.Token).GetAsyncEnumerator(timeout.Token);
        await UntilAsync(first, 10);
        await UntilAsync(second, 10);

        var buyer = NewBuyer();
        await buyer.AddedToCartAsync(product.Variants[0].Id, 3);
        await buyer.PlacedAsync();
        await UntilAsync(first, 7);
        await UntilAsync(second, 7);

        (await merchant.PostAsJsonAsync($"/api/merchant/products/{product.Id}/unpublish", new { version = product.Version }, Ct)).EnsureSuccessStatusCode();
        while (await first.MoveNextAsync())
        {
        }

        (await app.Client.GetAsync($"/api/marketplace/products/{product.Id}/live", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        static async Task UntilAsync(IAsyncEnumerator<LiveDto> events, int remaining)
        {
            do (await events.MoveNextAsync()).ShouldBeTrue();
            while (events.Current.Variants.Single().FlashSale?.Remaining != remaining);
        }
    }

    [Fact]
    public async Task Scheduling_and_listing_need_a_signed_in_merchant()
    {
        (await app.Client.GetAsync("/api/merchant/flash-sales", Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await app.Client.PostAsJsonAsync("/api/merchant/flash-sales", new { }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await NewBuyer().GetAsync("/api/merchant/flash-sales", Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    private async IAsyncEnumerable<LiveDto> WatchAsync(Guid productId, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        using var response = await app.Client.GetAsync($"/api/marketplace/products/{productId}/live", HttpCompletionOption.ResponseHeadersRead, ct);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("text/event-stream");
        await foreach (var item in SseParser.Create(await response.Content.ReadAsStreamAsync(ct)).EnumerateAsync(ct))
        {
            item.EventType.ShouldBe("offers");
            yield return JsonSerializer.Deserialize<LiveDto>(item.Data, JsonSerializerOptions.Web)!;
        }
    }

    private async Task<MarketplaceVariantDto> VariantAsync(MerchantProductDto product) =>
        (await app.Client.GetFromJsonAsync<ProductDetailDto>($"/api/marketplace/products/{product.Id}", Ct))!.Variants.Single();

    private static async Task<FlashSaleDto> ScheduledAsync(
        HttpClient merchant, MerchantProductDto product, long price, int units,
        DateTimeOffset? startsAt = null, DateTimeOffset? endsAt = null, int? limitPerAccount = null)
    {
        var response = await ScheduleAsync(merchant, product, price, units, startsAt, endsAt, limitPerAccount);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<FlashSaleDto>(Ct))!;
    }

    private static Task<HttpResponseMessage> ScheduleAsync(
        HttpClient merchant, MerchantProductDto product, long price, int units,
        DateTimeOffset? startsAt = null, DateTimeOffset? endsAt = null, int? limitPerAccount = null) =>
        merchant.PostAsJsonAsync("/api/merchant/flash-sales", new
        {
            startsAt = startsAt ?? DateTimeOffset.UtcNow.AddMinutes(-1),
            endsAt = endsAt ?? DateTimeOffset.UtcNow.AddHours(1),
            limitPerAccount,
            offers = new[] { new { variantId = product.Variants[0].Id, price, units } },
        }, Ct);

    private static async Task EventuallyAsync(Func<Task<bool>> condition, DateTimeOffset deadline)
    {
        while (!await condition())
        {
            DateTimeOffset.UtcNow.ShouldBeLessThan(deadline);
            await Task.Delay(100, Ct);
        }
    }
}
