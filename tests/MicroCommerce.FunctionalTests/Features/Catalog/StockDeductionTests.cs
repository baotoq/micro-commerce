using System.Net;
using System.Net.Http.Json;
using MicroCommerce.ApiService.Features.Catalog;
using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace MicroCommerce.FunctionalTests.Features.Catalog;

/// <summary>Reserved units leave stock once their Checkout is Paid, against a real PostgreSQL (007 User Story 2).</summary>
public class StockDeductionTests(ApiFixture app) : TestBase<ApiFixture>
{
    private static readonly TimeSpan Hold = TimeSpan.FromMinutes(5);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Paid_units_leave_stock_once_and_availability_stays()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var (other, _, _) = await app.NewMerchantAsync();
        var mug = await merchant.PublishedAsync(stock: 5);
        var bowl = await other.PublishedAsync(stock: 5);
        var id = CheckoutId.New();
        await ReserveAsync(id, Hold, (mug, 2), (bowl, 1));
        (await StockAsync(merchant, mug)).ShouldBe((5, 2));

        await ConsumeAsync(id);

        (await StockAsync(merchant, mug)).ShouldBe((3, 0));
        (await StockAsync(other, bowl)).ShouldBe((4, 0));
        (await merchant.AvailabilityAsync(mug)).ShouldBe(3);

        // Temporal can run it again, also at the same time, and a late release has nothing to give back.
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => ConsumeAsync(id)));
        await ReleaseAsync(id);
        (await StockAsync(merchant, mug)).ShouldBe((3, 0));
        (await merchant.AvailabilityAsync(mug)).ShouldBe(3);
    }

    [Fact]
    public async Task The_same_checkout_consumed_many_times_at_once_lowers_stock_once()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(stock: 10);
        var id = CheckoutId.New();
        await ReserveAsync(id, Hold, (product, 3));

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => ConsumeAsync(id)));

        (await StockAsync(merchant, product)).ShouldBe((7, 0));
    }

    [Fact]
    public async Task A_lapsed_reservation_is_still_consumed_and_a_released_one_is_not()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(stock: 5);
        var (lapsed, released) = (CheckoutId.New(), CheckoutId.New());
        await ReserveAsync(lapsed, TimeSpan.FromMinutes(-1), (product, 2));
        await ReserveAsync(released, Hold, (product, 1));
        await ReleaseAsync(released);

        await ConsumeAsync(lapsed);
        await ConsumeAsync(released);
        await ConsumeAsync(CheckoutId.New());

        (await StockAsync(merchant, product)).ShouldBe((3, 0));
    }

    [Fact]
    public async Task Many_paid_checkouts_and_new_reservations_at_once_lose_nothing()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var mug = await merchant.PublishedAsync(stock: 100);
        var bowl = await merchant.PublishedAsync(stock: 100);
        var paid = Enumerable.Range(0, 30).Select(_ => CheckoutId.New()).ToList();
        foreach (var id in paid) await ReserveAsync(id, Hold, (mug, 1), (bowl, 2));

        await Task.WhenAll(
            Task.WhenAll(paid.Select(ConsumeAsync)),
            Task.WhenAll(Enumerable.Range(0, 20).Select(i => ReserveAsync(CheckoutId.New(), Hold, i % 2 == 0 ? [(mug, 1), (bowl, 1)] : [(bowl, 1), (mug, 1)]))))
            .WaitAsync(TimeSpan.FromSeconds(60), Ct);

        (await StockAsync(merchant, mug)).ShouldBe((70, 20));
        (await StockAsync(merchant, bowl)).ShouldBe((40, 20));
    }

    [Fact]
    public async Task A_merchants_edit_and_a_sale_at_the_same_time_are_both_kept()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(stock: 10);

        // Each round races one edit that sets stock to 50 against one sale of 1.
        for (var round = 0; round < 10; round++)
        {
            var before = await merchant.GetOwnProductAsync(product.Id);
            var id = CheckoutId.New();
            await ReserveAsync(id, Hold, (product, 1));

            var edit = EditStockAsync(merchant, before, 50);
            await Task.WhenAll(edit, ConsumeAsync(id));

            var after = await StockAsync(merchant, product);
            if ((await edit).StatusCode == HttpStatusCode.OK)
            {
                after.ShouldBe((49, 0));
            }
            else
            {
                (await edit).StatusCode.ShouldBe(HttpStatusCode.Conflict);
                (await (await edit).ProblemAsync()).Type.ShouldBe("product-version-conflict");
                after.ShouldBe((before.Variants[0].Stock - 1, 0));
            }
        }
    }

    [Fact]
    public async Task A_merchant_who_read_the_stock_before_a_sale_must_reload_before_saving()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(stock: 10);
        var id = CheckoutId.New();
        await ReserveAsync(id, Hold, (product, 4));
        await ConsumeAsync(id);

        var stale = await EditStockAsync(merchant, product, 10);

        stale.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await StockAsync(merchant, product)).ShouldBe((6, 0));
    }

    [Fact]
    public async Task Stock_lowered_below_what_was_sold_becomes_zero()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var product = await merchant.PublishedAsync(stock: 5);
        var id = CheckoutId.New();
        await ReserveAsync(id, Hold, (product, 4));
        (await EditStockAsync(merchant, product, 2)).StatusCode.ShouldBe(HttpStatusCode.OK);

        await ConsumeAsync(id);

        (await StockAsync(merchant, product)).ShouldBe((0, 0));
    }

    [Fact]
    public async Task A_variant_edited_away_or_a_removed_product_does_not_stop_the_sale()
    {
        var (merchant, _, _) = await app.NewMerchantAsync();
        var kept = await merchant.PublishedAsync(stock: 5);
        var edited = await merchant.PublishedAsync(stock: 5);
        var id = CheckoutId.New();
        await ReserveAsync(id, Hold, (kept, 1), (edited, 1));
        var options = new[] { new { name = "Colour", values = new[] { "Red" } } };
        var edit = await merchant.PutAsJsonAsync($"/api/merchant/products/{edited.Id}", new
        {
            name = edited.Name,
            description = "",
            categoryId = edited.CategoryId,
            options,
            variants = new[] { ProductHelpers.VariantRequest(stock: 9, optionValues: "Red") },
            version = edited.Version,
        }, Ct);
        edit.StatusCode.ShouldBe(HttpStatusCode.OK, await edit.Content.ReadAsStringAsync(Ct));
        (await app.ClientFor(TestActor.PlatformOperator()).PostAsync($"/api/ops/products/{kept.Id}/remove", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        await ConsumeAsync(id);

        (await StockAsync(merchant, kept)).ShouldBe((4, 0));
        (await StockAsync(merchant, edited)).ShouldBe((9, 0));
    }

    private static async Task<(int Stock, int Reserved)> StockAsync(HttpClient merchant, MerchantProductDto product)
    {
        var variant = (await merchant.GetOwnProductAsync(product.Id)).Variants.Single();
        return (variant.Stock, variant.Reserved);
    }

    private static Task<HttpResponseMessage> EditStockAsync(HttpClient merchant, MerchantProductDto product, int stock) =>
        merchant.PutAsJsonAsync($"/api/merchant/products/{product.Id}", new
        {
            name = product.Name,
            description = "",
            categoryId = product.CategoryId,
            options = Array.Empty<object>(),
            variants = new[] { ProductHelpers.VariantRequest(stock: stock) },
            version = product.Version,
        }, Ct);

    private Task ConsumeAsync(CheckoutId id) => WithReservationsAsync(r => r.ConsumeAsync(id, Ct));

    private Task ReleaseAsync(CheckoutId id) => WithReservationsAsync(r => r.ReleaseAsync(id, Ct));

    private Task ReserveAsync(CheckoutId id, TimeSpan holdFor, params (MerchantProductDto Product, int Quantity)[] lines) =>
        WithReservationsAsync(async r => (await r.ReserveAsync(
            id,
            AccountId.From(Guid.NewGuid()),
            lines.ToDictionary(l => VariantId.From(l.Product.Variants[0].Id), l => new ReservationLine(l.Quantity)),
            DateTimeOffset.UtcNow + holdFor,
            Ct)).ShouldBeEmpty());

    private async Task WithReservationsAsync(Func<IStockReservations, Task> act)
    {
        using var scope = app.Services.CreateScope();
        await act(scope.ServiceProvider.GetRequiredService<IStockReservations>());
    }
}
