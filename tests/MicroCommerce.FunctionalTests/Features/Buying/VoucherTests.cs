using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MicroCommerce.ApiService.Features.Buying;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Temporalio.Client;

namespace MicroCommerce.FunctionalTests.Features.Buying;

/// <summary>Vouchers end to end: a Merchant's own list, using one at placement, limits, races and giving uses back (022 User Stories 1 and 2).</summary>
public class VoucherTests(ApiFixture app) : TestBase<ApiFixture>
{
    private sealed record VoucherDto(
        Guid Id, string Status, string Code, long? DiscountAmount, int? DiscountPercent, long? DiscountLimit, long? MinimumSpend,
        DateTimeOffset StartsAt, DateTimeOffset EndsAt, int TotalUses, int UsesPerAccount, int Used, int Version);

    private sealed record ResultDto(Guid MerchantId, string Code, long Discount, string? Reason, long? MinimumSpend);

    private sealed record PreviewDto(long ItemsTotal, long DiscountTotal, long ShippingTotal, long Total, List<ResultDto> Vouchers);

    private sealed record Choice(Guid MerchantId, string Code);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private HttpClient NewBuyer() => app.ClientFor(TestActor.Buyer());

    [Fact]
    public async Task A_voucher_takes_its_percentage_off_its_own_merchants_lines_only()
    {
        var (merchant, shop, _) = await app.NewMerchantAsync();
        var (other, otherShop, _) = await app.NewMerchantAsync();
        await CreatedAsync(merchant, new { code = "tet2027", discountPercent = 10, discountLimit = 50_000, minimumSpend = 200_000 });
        await CreatedAsync(other, new { code = "TET2027", discountAmount = 500_000 });
        var buyer = NewBuyer();
        await buyer.AddedToCartAsync((await merchant.PublishedAsync(300_000)).Variants[0].Id);
        await buyer.AddedToCartAsync((await other.PublishedAsync(80_000)).Variants[0].Id);

        // Codes are unique per Merchant only, and letter case doesn't matter.
        var one = await PreviewAsync(buyer, new Choice(shop.MerchantId, "Tet2027"));
        (one.ItemsTotal, one.DiscountTotal, one.ShippingTotal, one.Total).ShouldBe((380_000, 30_000, 60_000, 410_000));
        one.Vouchers.ShouldBe([new ResultDto(shop.MerchantId, "TET2027", 30_000, null, null)]);

        // The second takes off all the lines cost, but never the Shipping Fee.
        Choice[] both = [new(shop.MerchantId, "TET2027"), new(otherShop.MerchantId, "TET2027")];
        (await PreviewAsync(buyer, both)).Total.ShouldBe(330_000);
        var checkout = await PlacedAsync(buyer, 330_000, both);

        (checkout.ItemsTotal, checkout.DiscountTotal, checkout.Total).ShouldBe((380_000, 110_000, 330_000));
        checkout.Merchants.Select(m => (m.MerchantId, m.Subtotal, m.VoucherCode, m.Discount, m.ShippingFee)).ShouldBe(
            [(shop.MerchantId, 300_000L, "TET2027", 30_000L, 30_000L), (otherShop.MerchantId, 80_000L, "TET2027", 80_000L, 30_000L)], ignoreOrder: true);
        var read = (await buyer.GetFromJsonAsync<CheckoutDto>($"/api/checkouts/{checkout.Id}", Ct))!;
        (read.DiscountTotal, read.Total).ShouldBe((110_000, 330_000));
        (await ListAsync(merchant)).Single().Used.ShouldBe(1);
    }

    [Fact]
    public async Task A_voucher_applies_on_top_of_a_flash_sale()
    {
        var (merchant, shop, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(100_000);
        (await merchant.PostAsJsonAsync("/api/merchant/flash-sales", new
        {
            startsAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            endsAt = DateTimeOffset.UtcNow.AddHours(1),
            offers = new[] { new { variantId = product.Variants[0].Id, price = 60_000, units = 5 } },
        }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Created);
        await CreatedAsync(merchant, new { code = "HALF", discountPercent = 50 });
        var buyer = NewBuyer();
        await buyer.AddedToCartAsync(product.Variants[0].Id);

        (await PlacedAsync(buyer, 60_000, new Choice(shop.MerchantId, "HALF"))).Merchants.Single().Discount.ShouldBe(30_000);
    }

    [Fact]
    public async Task A_voucher_that_cant_be_used_is_refused_with_the_reason()
    {
        var (merchant, shop, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(100_000);
        await CreatedAsync(merchant, new { code = "LATER", discountAmount = 1_000 }, startsAt: DateTimeOffset.UtcNow.AddHours(1));
        var over = await CreatedAsync(merchant, new { code = "OVER", discountAmount = 1_000 });
        await EndedAsync(merchant, over);
        await CreatedAsync(merchant, new { code = "BIGSPEND", discountAmount = 1_000, minimumSpend = 100_001 });
        await CreatedAsync(merchant, new { code = "ONCE", discountAmount = 1_000, totalUses = 1 });
        var buyer = NewBuyer();
        await buyer.AddedToCartAsync(product.Variants[0].Id);
        await PlacedAsync(buyer, 129_000, new Choice(shop.MerchantId, "ONCE"));
        await buyer.AddedToCartAsync(product.Variants[0].Id);
        var next = NewBuyer();
        await next.AddedToCartAsync(product.Variants[0].Id);

        (await ReasonAsync(next, "NOPE1")).ShouldBe(("Unknown", null));
        (await ReasonAsync(next, "no such code!")).ShouldBe(("Unknown", null));
        (await ReasonAsync(next, "LATER")).ShouldBe(("NotStarted", null));
        (await ReasonAsync(next, "OVER")).ShouldBe(("Ended", null));
        (await ReasonAsync(next, "BIGSPEND")).ShouldBe(("BelowMinimum", 100_001));
        (await ReasonAsync(next, "ONCE")).ShouldBe(("UsedUp", null));
        (await ReasonAsync(buyer, "ONCE")).ShouldBe(("AlreadyUsed", null));

        // Placing checks the same things, and places nothing.
        var refused = await PlaceAsync(next, 130_000, new Choice(shop.MerchantId, "ONCE"));
        refused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await refused.ProblemAsync()).Type.ShouldBe("vouchers-not-usable");
        (await RefusedAsync(refused)).ShouldBe([new ResultDto(shop.MerchantId, "ONCE", 0, "UsedUp", null)]);
        (await next.CartAsync()).Lines.Count.ShouldBe(1);

        async Task<(string?, long?)> ReasonAsync(HttpClient client, string code)
        {
            var preview = await PreviewAsync(client, new Choice(shop.MerchantId, code));
            (preview.DiscountTotal, preview.Total).ShouldBe((0, 130_000));
            return (preview.Vouchers.Single().Reason, preview.Vouchers.Single().MinimumSpend);
        }
    }

    [Fact]
    public async Task The_total_must_be_the_one_after_the_discount()
    {
        var (merchant, shop, _) = await app.NewMerchantAsync();
        await CreatedAsync(merchant, new { code = "MINUS10", discountAmount = 10_000 });
        var buyer = NewBuyer();
        await buyer.AddedToCartAsync((await merchant.PublishedAsync(100_000)).Variants[0].Id);

        var refused = await PlaceAsync(buyer, 130_000, new Choice(shop.MerchantId, "MINUS10"));

        (await refused.ProblemAsync()).Type.ShouldBe("checkout-total-changed");
        await PlacedAsync(buyer, 120_000, new Choice(shop.MerchantId, "MINUS10"));
    }

    [Fact]
    public async Task A_hundred_buyers_racing_for_ten_uses_get_exactly_ten()
    {
        var (merchant, shop, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(100_000, stock: 1_000);
        await CreatedAsync(merchant, new { code = "FIRST10", discountAmount = 10_000, totalUses = 10 });
        var buyers = Enumerable.Range(0, 100).Select(_ => NewBuyer()).ToList();
        await Task.WhenAll(buyers.Select(b => b.AddedToCartAsync(product.Variants[0].Id)));

        var responses = await Task.WhenAll(buyers.Select(b => PlaceAsync(b, 120_000, new Choice(shop.MerchantId, "FIRST10"))));

        responses.Count(r => r.StatusCode == HttpStatusCode.Created).ShouldBe(10);
        var refused = responses.Where(r => r.StatusCode != HttpStatusCode.Created).ToList();
        refused.ShouldAllBe(r => r.StatusCode == HttpStatusCode.Conflict);
        foreach (var response in refused) (await RefusedAsync(response)).Single().Reason.ShouldBe("UsedUp");
        (await ListAsync(merchant)).Single().Used.ShouldBe(10);
        // Those who lost the race under the lock give their stock back.
        await EventuallyAsync(async () => await merchant.AvailabilityAsync(product) == 990);
    }

    [Fact]
    public async Task An_expired_checkout_gives_the_use_back()
    {
        var (merchant, shop, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(100_000);
        await CreatedAsync(merchant, new { code = "ONCE", discountAmount = 10_000, totalUses = 1 });
        var buyer = NewBuyer();
        await buyer.AddedToCartAsync(product.Variants[0].Id);
        var checkout = await PlacedAsync(buyer, 120_000, new Choice(shop.MerchantId, "ONCE"));

        var handle = app.Services.GetRequiredService<ITemporalClient>()
            .GetWorkflowHandle<CheckoutWorkflow>(CheckoutWorkflow.WorkflowId(CheckoutId.From(checkout.Id)));
        await handle.SignalAsync(wf => wf.PaymentWindowElapsedAsync());
        await handle.GetResultAsync().WaitAsync(TimeSpan.FromSeconds(30), Ct);

        (await ListAsync(merchant)).Single().Used.ShouldBe(0);
        await buyer.AddedToCartAsync(product.Variants[0].Id);
        await PlacedAsync(buyer, 120_000, new Choice(shop.MerchantId, "ONCE"));
        // What was placed first still shows what it would have cost.
        (await buyer.GetFromJsonAsync<CheckoutDto>($"/api/checkouts/{checkout.Id}", Ct))!.DiscountTotal.ShouldBe(10_000);
    }

    [Fact]
    public async Task Once_used_a_voucher_only_ends_earlier_or_gets_more_uses_and_a_placed_checkout_keeps_it()
    {
        var (merchant, shop, _) = await app.NewMerchantAsync();
        var voucher = await CreatedAsync(merchant, new { code = "MINUS10", discountAmount = 5_000 });
        voucher = await ChangedAsync(merchant, voucher with { DiscountAmount = 10_000 });
        var buyer = NewBuyer();
        await buyer.AddedToCartAsync((await merchant.PublishedAsync(100_000)).Variants[0].Id);
        var checkout = await PlacedAsync(buyer, 120_000, new Choice(shop.MerchantId, "MINUS10"));

        (await ChangeAsync(merchant, voucher with { DiscountAmount = 1 })).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        var raised = await ChangedAsync(merchant, voucher with { TotalUses = 500 });
        (raised.TotalUses, raised.Used, raised.Version).ShouldBe((500, 1, 3));
        var stale = await ChangeAsync(merchant, voucher with { TotalUses = 600 });
        stale.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await stale.ProblemAsync()).Type.ShouldBe("voucher-version-conflict");

        (await EndedAsync(merchant, voucher)).Status.ShouldBe("Ended");
        (await EndedAsync(merchant, voucher)).Status.ShouldBe("Ended");
        (await buyer.GetFromJsonAsync<CheckoutDto>($"/api/checkouts/{checkout.Id}", Ct))!.Total.ShouldBe(120_000);
    }

    [Fact]
    public async Task A_code_is_unique_within_its_merchant_ignoring_letter_case()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        await CreatedAsync(merchant, new { code = "SUMMER", discountAmount = 1_000 });
        var other = await CreatedAsync(merchant, new { code = "WINTER", discountAmount = 1_000 });

        var taken = await CreateAsync(merchant, new { code = "summer", discountAmount = 1_000 });
        taken.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await taken.ProblemAsync()).Type.ShouldBe("voucher-code-taken");
        (await (await ChangeAsync(merchant, other with { Code = "Summer" })).ProblemAsync()).Type.ShouldBe("voucher-code-taken");
    }

    [Fact]
    public async Task A_merchant_sees_and_changes_only_its_own_vouchers_newest_first()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var (other, _, _) = await app.NewMerchantAsync();
        var first = await CreatedAsync(merchant, new { code = "FIRST", discountAmount = 1_000 });
        await CreatedAsync(merchant, new { code = "SECOND", discountAmount = 1_000 });

        (await ListAsync(merchant)).Select(v => v.Code).ShouldBe(["SECOND", "FIRST"]);
        (await ListAsync(other)).ShouldBeEmpty();
        (await ChangeAsync(other, first)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await other.PostAsync($"/api/merchant/vouchers/{first.Id}/end", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Invalid_fields_are_named()
    {
        var (merchant, shop, _) = await app.NewMerchantAsync();

        var response = await merchant.PostAsJsonAsync("/api/merchant/vouchers", new
        {
            code = "A B",
            discountPercent = 91,
            discountLimit = 0,
            minimumSpend = -1,
            startsAt = DateTimeOffset.UtcNow,
            endsAt = DateTimeOffset.UtcNow.AddHours(-1),
            totalUses = 0,
            usesPerAccount = 0,
        }, Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.ProblemAsync()).Errors!.Keys.ShouldBe(
            ["code", "discountPercent", "discountLimit", "minimumSpend", "endsAt", "totalUses", "usesPerAccount"], ignoreOrder: true);

        foreach (var discount in new object[] { new { code = "BOTH", discountAmount = 1, discountPercent = 1 }, new { code = "NONE" } })
            (await (await CreateAsync(merchant, discount)).ProblemAsync()).Errors!.Keys.ShouldBe(["discountAmount"]);

        // At most one Voucher per Merchant (FR-004).
        var twice = await NewBuyer().PostAsJsonAsync("/api/checkouts/preview", new
        {
            vouchers = new[] { new Choice(shop.MerchantId, "ONE1"), new Choice(shop.MerchantId, "TWO2") },
        }, Ct);
        twice.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await twice.ProblemAsync()).Errors!.Keys.ShouldBe(["vouchers"]);
    }

    [Fact]
    public async Task Every_operation_needs_the_right_account()
    {
        var id = Guid.NewGuid();
        foreach (var (client, expected) in new[] { (app.Client, HttpStatusCode.Unauthorized), (NewBuyer(), HttpStatusCode.Forbidden) })
        {
            (await client.GetAsync("/api/merchant/vouchers", Ct)).StatusCode.ShouldBe(expected);
            (await client.PostAsJsonAsync("/api/merchant/vouchers", new { }, Ct)).StatusCode.ShouldBe(expected);
            (await client.PutAsJsonAsync($"/api/merchant/vouchers/{id}", new { }, Ct)).StatusCode.ShouldBe(expected);
            (await client.PostAsync($"/api/merchant/vouchers/{id}/end", null, Ct)).StatusCode.ShouldBe(expected);
        }

        (await app.Client.PostAsJsonAsync("/api/checkouts/preview", new { vouchers = Array.Empty<Choice>() }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    /// <summary>Creates a Voucher that runs for an hour with 100 uses, unless <paramref name="terms"/> says otherwise.</summary>
    private static Task<HttpResponseMessage> CreateAsync(HttpClient merchant, object terms, DateTimeOffset? startsAt = null)
    {
        var body = JsonSerializer.SerializeToNode(new
        {
            startsAt = startsAt ?? DateTimeOffset.UtcNow.AddMinutes(-1),
            endsAt = (startsAt ?? DateTimeOffset.UtcNow).AddHours(1),
            totalUses = 100,
        })!.AsObject();
        foreach (var (name, value) in JsonSerializer.SerializeToNode(terms)!.AsObject()) body[name] = value?.DeepClone();
        return merchant.PostAsJsonAsync("/api/merchant/vouchers", body, Ct);
    }

    private static async Task<VoucherDto> CreatedAsync(HttpClient merchant, object terms, DateTimeOffset? startsAt = null) =>
        await ReadAsync<VoucherDto>(await CreateAsync(merchant, terms, startsAt), HttpStatusCode.Created);

    private static Task<HttpResponseMessage> ChangeAsync(HttpClient merchant, VoucherDto voucher) =>
        merchant.PutAsJsonAsync($"/api/merchant/vouchers/{voucher.Id}", voucher, Ct);

    private static async Task<VoucherDto> ChangedAsync(HttpClient merchant, VoucherDto voucher) =>
        await ReadAsync<VoucherDto>(await ChangeAsync(merchant, voucher), HttpStatusCode.OK);

    private static async Task<VoucherDto> EndedAsync(HttpClient merchant, VoucherDto voucher) =>
        await ReadAsync<VoucherDto>(await merchant.PostAsync($"/api/merchant/vouchers/{voucher.Id}/end", null, Ct), HttpStatusCode.OK);

    private static async Task<List<VoucherDto>> ListAsync(HttpClient merchant) =>
        (await merchant.GetFromJsonAsync<PageDto<VoucherDto>>("/api/merchant/vouchers", Ct))!.Items;

    private static async Task<PreviewDto> PreviewAsync(HttpClient buyer, params Choice[] vouchers) =>
        await ReadAsync<PreviewDto>(await buyer.PostAsJsonAsync("/api/checkouts/preview", new { vouchers }, Ct), HttpStatusCode.OK);

    private static Task<HttpResponseMessage> PlaceAsync(HttpClient buyer, long expectedTotal, params Choice[] vouchers) =>
        buyer.PostAsJsonAsync("/api/checkouts", new { deliveryAddress = BuyingHelpers.Delivery, expectedTotal, vouchers }, Ct);

    private static async Task<CheckoutDto> PlacedAsync(HttpClient buyer, long expectedTotal, params Choice[] vouchers) =>
        await ReadAsync<CheckoutDto>(await PlaceAsync(buyer, expectedTotal, vouchers), HttpStatusCode.Created);

    private static async Task<List<ResultDto>> RefusedAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return json.RootElement.GetProperty("vouchers").Deserialize<List<ResultDto>>(JsonSerializerOptions.Web)!;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected)
    {
        response.StatusCode.ShouldBe(expected, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<T>(Ct))!;
    }

    private static async Task EventuallyAsync(Func<Task<bool>> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        while (!await condition()) await Task.Delay(100, timeout.Token);
    }
}
