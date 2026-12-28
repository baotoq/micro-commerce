using System.Net;
using System.Net.Http.Json;
using MicroCommerce.ApiService.Features.Catalog;
using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace MicroCommerce.FunctionalTests.Features.Catalog;

/// <summary>Reserved units leave stock once their Order is Paid, against a real PostgreSQL (041).</summary>
public class StockDeductionTests(ApiFixture app) : TestBase<ApiFixture>
{
    private static readonly TimeSpan Hold = TimeSpan.FromMinutes(5);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Paid_units_leave_stock_once_and_availability_stays()
    {
        var admin = app.NewAdmin();
        var mug = await admin.PublishedAsync(stock: 5);
        var bowl = await admin.PublishedAsync(stock: 5);
        var id = OrderId.New();
        await ReserveAsync(id, Hold, (mug, 2), (bowl, 1));
        (await StockAsync(admin, mug)).ShouldBe((5, 2));

        await ConsumeAsync(id);

        (await StockAsync(admin, mug)).ShouldBe((3, 0));
        (await StockAsync(admin, bowl)).ShouldBe((4, 0));
        (await admin.AvailabilityAsync(mug)).ShouldBe(3);

        // Temporal can run it again, also at the same time, and a late release has nothing to give back.
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => ConsumeAsync(id)));
        await ReleaseAsync(id);
        (await StockAsync(admin, mug)).ShouldBe((3, 0));
        (await admin.AvailabilityAsync(mug)).ShouldBe(3);
    }

    [Fact]
    public async Task The_same_order_consumed_many_times_at_once_lowers_stock_once()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync(stock: 10);
        var id = OrderId.New();
        await ReserveAsync(id, Hold, (product, 3));

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => ConsumeAsync(id)));

        (await StockAsync(admin, product)).ShouldBe((7, 0));
    }

    [Fact]
    public async Task A_lapsed_reservation_is_still_consumed_and_a_released_one_is_not()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync(stock: 5);
        var (lapsed, released) = (OrderId.New(), OrderId.New());
        await ReserveAsync(lapsed, TimeSpan.FromMinutes(-1), (product, 2));
        await ReserveAsync(released, Hold, (product, 1));
        await ReleaseAsync(released);

        await ConsumeAsync(lapsed);
        await ConsumeAsync(released);
        await ConsumeAsync(OrderId.New());

        (await StockAsync(admin, product)).ShouldBe((3, 0));
    }

    [Fact]
    public async Task Many_paid_orders_and_new_reservations_at_once_lose_nothing()
    {
        var admin = app.NewAdmin();
        var mug = await admin.PublishedAsync(stock: 100);
        var bowl = await admin.PublishedAsync(stock: 100);
        var paid = Enumerable.Range(0, 30).Select(_ => OrderId.New()).ToList();
        foreach (var id in paid) await ReserveAsync(id, Hold, (mug, 1), (bowl, 2));

        await Task.WhenAll(
            Task.WhenAll(paid.Select(ConsumeAsync)),
            Task.WhenAll(Enumerable.Range(0, 20).Select(i => ReserveAsync(OrderId.New(), Hold, i % 2 == 0 ? [(mug, 1), (bowl, 1)] : [(bowl, 1), (mug, 1)]))))
            .WaitAsync(TimeSpan.FromSeconds(60), Ct);

        (await StockAsync(admin, mug)).ShouldBe((70, 20));
        (await StockAsync(admin, bowl)).ShouldBe((40, 20));
    }

    [Fact]
    public async Task An_admins_edit_and_a_sale_at_the_same_time_are_both_kept()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync(stock: 10);

        // Each round races one edit that sets stock to 50 against one sale of 1.
        for (var round = 0; round < 10; round++)
        {
            var before = await admin.ProductAsync(product.Id);
            var id = OrderId.New();
            await ReserveAsync(id, Hold, (product, 1));

            var edit = EditStockAsync(admin, before, 50);
            await Task.WhenAll(edit, ConsumeAsync(id));

            var after = await StockAsync(admin, product);
            if ((await edit).StatusCode == HttpStatusCode.OK)
            {
                after.ShouldBe((49, 0));
            }
            else
            {
                (await edit).StatusCode.ShouldBe(HttpStatusCode.Conflict);
                (await (await edit).ProblemAsync()).Type.ShouldBe("product-version-conflict");
                after.ShouldBe((before.Stock - 1, 0));
            }
        }
    }

    [Fact]
    public async Task An_admin_who_read_the_stock_before_a_sale_must_reload_before_saving()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync(stock: 10);
        var id = OrderId.New();
        await ReserveAsync(id, Hold, (product, 4));
        await ConsumeAsync(id);

        var stale = await EditStockAsync(admin, product, 10);

        stale.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await StockAsync(admin, product)).ShouldBe((6, 0));
    }

    [Fact]
    public async Task Stock_lowered_below_what_was_sold_becomes_zero()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync(stock: 5);
        var id = OrderId.New();
        await ReserveAsync(id, Hold, (product, 4));
        (await EditStockAsync(admin, product, 2)).StatusCode.ShouldBe(HttpStatusCode.OK);

        await ConsumeAsync(id);

        (await StockAsync(admin, product)).ShouldBe((0, 0));
    }

    [Fact]
    public async Task An_unpublished_product_does_not_stop_the_sale()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync(stock: 5);
        var id = OrderId.New();
        await ReserveAsync(id, Hold, (product, 1));
        (await admin.PostAsJsonAsync($"/api/admin/products/{product.Id}/unpublish", new { version = product.Version }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        await ConsumeAsync(id);

        (await StockAsync(admin, product)).ShouldBe((4, 0));
    }

    private static async Task<(int Stock, int Reserved)> StockAsync(HttpClient admin, AdminProductDto product)
    {
        var current = await admin.ProductAsync(product.Id);
        return (current.Stock, current.Reserved);
    }

    private static Task<HttpResponseMessage> EditStockAsync(HttpClient admin, AdminProductDto product, int stock) =>
        admin.EditAsync(product.Id, ProductHelpers.UpdateRequest(product, stock: stock));

    private Task ConsumeAsync(OrderId id) => WithReservationsAsync(r => r.ConsumeAsync(id, Ct));

    private Task ReleaseAsync(OrderId id) => WithReservationsAsync(r => r.ReleaseAsync(id, Ct));

    private Task ReserveAsync(OrderId id, TimeSpan holdFor, params (AdminProductDto Product, int Quantity)[] lines) =>
        WithReservationsAsync(async r => (await r.ReserveAsync(
            id,
            lines.ToDictionary(l => ProductId.From(l.Product.Id), l => l.Quantity),
            DateTimeOffset.UtcNow + holdFor,
            Ct)).ShouldBeEmpty());

    private async Task WithReservationsAsync(Func<IStockReservations, Task> act)
    {
        using var scope = app.Services.CreateScope();
        await act(scope.ServiceProvider.GetRequiredService<IStockReservations>());
    }
}
