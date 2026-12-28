using System.Net;
using MicroCommerce.Contracts.Inventory.V1;

namespace MicroCommerce.FunctionalTests.Features.Inventory;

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
        var id = Guid.NewGuid();
        await ReserveAsync(id, Hold, (mug, 2), (bowl, 1));
        (await StockAsync(admin, mug)).ShouldBe((5, 2));

        await ConsumeAsync(id);

        (await StockAsync(admin, mug)).ShouldBe((3, 0));
        (await StockAsync(admin, bowl)).ShouldBe((4, 0));
        (await admin.AvailabilityAsync(mug)).ShouldBe(3);

        // Checkout can ask again, also at the same time, and a late release has nothing to give back.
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
        var id = Guid.NewGuid();
        await ReserveAsync(id, Hold, (product, 3));

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => ConsumeAsync(id)));

        (await StockAsync(admin, product)).ShouldBe((7, 0));
    }

    [Fact]
    public async Task A_lapsed_reservation_is_still_consumed_and_a_released_one_is_not()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync(stock: 5);
        var (lapsed, released) = (Guid.NewGuid(), Guid.NewGuid());
        await ReserveAsync(lapsed, TimeSpan.FromMinutes(-1), (product, 2));
        await ReserveAsync(released, Hold, (product, 1));
        await ReleaseAsync(released);

        await ConsumeAsync(lapsed);
        await ConsumeAsync(released);
        await ConsumeAsync(Guid.NewGuid());

        (await StockAsync(admin, product)).ShouldBe((3, 0));
    }

    [Fact]
    public async Task Many_paid_orders_and_new_reservations_at_once_lose_nothing()
    {
        var admin = app.NewAdmin();
        var mug = await admin.PublishedAsync(stock: 100);
        var bowl = await admin.PublishedAsync(stock: 100);
        var paid = Enumerable.Range(0, 30).Select(_ => Guid.NewGuid()).ToList();
        foreach (var id in paid) await ReserveAsync(id, Hold, (mug, 1), (bowl, 2));

        await Task.WhenAll(
            Task.WhenAll(paid.Select(ConsumeAsync)),
            Task.WhenAll(Enumerable.Range(0, 20).Select(i => ReserveAsync(Guid.NewGuid(), Hold, i % 2 == 0 ? [(mug, 1), (bowl, 1)] : [(bowl, 1), (mug, 1)]))))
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
            var before = await admin.StockAsync(product.Id);
            var id = Guid.NewGuid();
            await ReserveAsync(id, Hold, (product, 1));

            var edit = admin.SetStockAsync(product.Id, 50, before.Version);
            await Task.WhenAll(edit, ConsumeAsync(id));

            var after = await StockAsync(admin, product);
            if ((await edit).StatusCode == HttpStatusCode.OK)
            {
                after.ShouldBe((49, 0));
            }
            else
            {
                (await edit).StatusCode.ShouldBe(HttpStatusCode.Conflict);
                (await (await edit).ProblemAsync()).Type.ShouldBe("stock-version-conflict");
                after.ShouldBe((before.Stock - 1, 0));
            }
        }
    }

    [Fact]
    public async Task An_admin_who_read_the_stock_before_a_sale_must_reload_before_saving()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync(stock: 10);
        var id = Guid.NewGuid();
        await ReserveAsync(id, Hold, (product, 4));
        await ConsumeAsync(id);

        var stale = await admin.SetStockAsync(product.Id, 10, product.StockVersion);

        stale.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await StockAsync(admin, product)).ShouldBe((6, 0));
    }

    [Fact]
    public async Task Stock_lowered_below_what_was_sold_becomes_zero()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync(stock: 5);
        var id = Guid.NewGuid();
        await ReserveAsync(id, Hold, (product, 4));
        (await admin.SetStockAsync(product.Id, 2, product.StockVersion)).StatusCode.ShouldBe(HttpStatusCode.OK);

        await ConsumeAsync(id);

        (await StockAsync(admin, product)).ShouldBe((0, 0));
    }

    [Fact]
    public async Task An_unpublished_product_does_not_stop_the_sale()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync(stock: 5);
        var id = Guid.NewGuid();
        await ReserveAsync(id, Hold, (product, 1));
        ApiFixture.Catalog.Unpublish(product.Id);

        await ConsumeAsync(id);

        (await StockAsync(admin, product)).ShouldBe((4, 0));
    }

    private static async Task<(int Stock, int Reserved)> StockAsync(HttpClient admin, TestProduct product)
    {
        var current = await admin.StockAsync(product.Id);
        return (current.Stock, current.Reserved);
    }

    private Task ConsumeAsync(Guid id) => app.Inventory().ConsumeAsync(new ConsumeRequest { OrderId = id.ToString() }, cancellationToken: Ct).ResponseAsync;

    private Task ReleaseAsync(Guid id) => app.Inventory().ReleaseAsync(new ReleaseRequest { OrderId = id.ToString() }, cancellationToken: Ct).ResponseAsync;

    private async Task ReserveAsync(Guid id, TimeSpan holdFor, params (TestProduct Product, int Quantity)[] lines) =>
        (await app.ReserveAsync(id, holdFor, lines)).ShouldBeEmpty();
}
