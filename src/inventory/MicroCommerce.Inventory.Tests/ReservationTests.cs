using System.Net;
using System.Net.Http.Json;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using MicroCommerce.Contracts.Inventory.V1;

namespace MicroCommerce.Inventory.Tests;

/// <summary>What Checkout asks of Inventory with gRPC, against a real PostgreSQL (041).</summary>
public class ReservationTests(InventoryFixture app) : TestBase<InventoryFixture>
{
    private static readonly TimeSpan Hold = TimeSpan.FromMinutes(5);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Scenario 4
    [Fact]
    public async Task One_short_line_holds_nothing_and_says_how_many_are_left()
    {
        var admin = app.NewAdmin();
        var (fine, scarce) = (await admin.CountedAsync(stock: 5), await admin.CountedAsync(stock: 1));

        var shortfalls = await app.ReserveAsync(Guid.NewGuid(), Hold, (fine, 1), (scarce, 2));

        shortfalls.ShouldBe([new Shortfall { ProductId = scarce.Id.ToString(), Availability = 1 }]);
        (await admin.AvailabilityAsync(fine)).ShouldBe(5);
        (await admin.AvailabilityAsync(scarce)).ShouldBe(1);
    }

    // FR-008
    [Fact]
    public async Task Two_hundred_orders_racing_for_ten_units_get_exactly_ten()
    {
        var admin = app.NewAdmin();
        var product = await admin.CountedAsync(stock: 10);

        var shortfalls = await Task.WhenAll(Enumerable.Range(0, 200).Select(_ => app.ReserveAsync(Guid.NewGuid(), Hold, (product, 1))));

        shortfalls.Count(s => s.Count == 0).ShouldBe(10);
        (await admin.AvailabilityAsync(product)).ShouldBe(0);
    }

    [Fact]
    public async Task Orders_that_share_products_in_a_different_order_all_finish()
    {
        var admin = app.NewAdmin();
        var (mug, bowl) = (await admin.CountedAsync(stock: 40), await admin.CountedAsync(stock: 40));

        await Task.WhenAll(Enumerable.Range(0, 40).Select(i => i % 2 == 0
            ? app.ReservedAsync(Guid.NewGuid(), (mug, 1), (bowl, 1))
            : app.ReservedAsync(Guid.NewGuid(), (bowl, 1), (mug, 1)))).WaitAsync(TimeSpan.FromSeconds(30), Ct);

        (await admin.AvailabilityAsync(mug)).ShouldBe(0);
        (await admin.AvailabilityAsync(bowl)).ShouldBe(0);
    }

    // Scenario 5
    [Fact]
    public async Task An_admin_can_lower_stock_below_what_is_held_and_buyers_see_none_left()
    {
        var admin = app.NewAdmin();
        var product = await admin.CountedAsync(stock: 5);
        await app.ReservedAsync(Guid.NewGuid(), (product, 4));

        var edited = await admin.SetStockAsync(product.Id, 2, product.StockVersion);

        edited.StatusCode.ShouldBe(HttpStatusCode.OK, await edited.Content.ReadAsStringAsync(Ct));
        var saved = (await edited.Content.ReadFromJsonAsync<StockDto>(Ct))!;
        (saved.Stock, saved.Reserved).ShouldBe((2, 4));
        (await admin.AvailabilityAsync(product)).ShouldBe(0);
    }

    // FR-004, FR-005
    [Fact]
    public async Task A_reservation_past_its_deadline_stops_counting_and_a_repeat_reserves_once()
    {
        var admin = app.NewAdmin();
        var product = await admin.CountedAsync(stock: 3);

        (await app.ReserveAsync(Guid.NewGuid(), TimeSpan.FromSeconds(-1), (product, 3))).ShouldBeEmpty();
        (await admin.AvailabilityAsync(product)).ShouldBe(3);

        var id = Guid.NewGuid();
        await app.ReservedAsync(id, (product, 2));
        await app.ReservedAsync(id, (product, 2));
        (await admin.AvailabilityAsync(product)).ShouldBe(1);
    }

    // FR-005: the last unit of a Paid Order must not be sold again while Inventory or Checkout is away.
    [Fact]
    public async Task A_kept_reservation_goes_on_past_its_first_deadline_and_a_released_one_stays_released()
    {
        var admin = app.NewAdmin();
        var (mug, bowl) = (await admin.CountedAsync(stock: 1), await admin.CountedAsync(stock: 1));
        var (kept, released) = (Guid.NewGuid(), Guid.NewGuid());
        (await app.ReserveAsync(kept, TimeSpan.FromSeconds(-1), (mug, 1))).ShouldBeEmpty();
        await app.ReservedAsync(released, (bowl, 1));
        await app.Inventory().ReleaseAsync(new ReleaseRequest { OrderId = released.ToString() }, cancellationToken: Ct);

        await KeepAsync(kept, TimeSpan.FromHours(24));
        await KeepAsync(kept, TimeSpan.FromSeconds(-1)); // Never shorter.
        await KeepAsync(released, TimeSpan.FromHours(24));
        await KeepAsync(Guid.NewGuid(), TimeSpan.FromHours(24));

        (await app.ReserveAsync(Guid.NewGuid(), Hold, (mug, 1))).ShouldHaveSingleItem().Availability.ShouldBe(0);
        (await admin.AvailabilityAsync(bowl)).ShouldBe(1);
    }

    private async Task KeepAsync(Guid id, TimeSpan holdFor) => await app.Inventory().KeepAsync(
        new KeepRequest { OrderId = id.ToString(), HoldUntil = Timestamp.FromDateTimeOffset(DateTimeOffset.UtcNow + holdFor) }, cancellationToken: Ct);

    [Fact]
    public async Task Cart_reads_what_is_available_of_several_products_at_once()
    {
        var admin = app.NewAdmin();
        var (mug, bowl, uncounted) = (await admin.CountedAsync(stock: 5), await admin.CountedAsync(stock: 1), Guid.NewGuid());
        await app.ReservedAsync(Guid.NewGuid(), (bowl, 1));

        var request = new GetAvailabilityRequest { ProductIds = { mug.Id.ToString(), bowl.Id.ToString(), uncounted.ToString(), mug.Id.ToString() } };
        var response = await app.Inventory().GetAvailabilityAsync(request, cancellationToken: Ct);

        response.Products.ToDictionary(p => Guid.Parse(p.ProductId), p => p.Availability)
            .ShouldBe(new Dictionary<Guid, int> { [mug.Id] = 5, [bowl.Id] = 0, [uncounted] = 0 }, ignoreOrder: true);
    }

    [Fact]
    public async Task A_call_without_the_right_token_is_refused()
    {
        var stranger = new InventoryService.InventoryServiceClient(app.CallsFromService("guess"));
        // Not even an Admin: this is not for people.
        var admin = new InventoryService.InventoryServiceClient(app.CallsFromService(TestIdentity.TokenFor(TestActor.Admin())));

        foreach (var caller in new[] { stranger, admin })
        {
            var refused = await Should.ThrowAsync<RpcException>(
                caller.ReleaseAsync(new ReleaseRequest { OrderId = Guid.NewGuid().ToString() }, cancellationToken: Ct).ResponseAsync);
            refused.StatusCode.ShouldBe(StatusCode.Unauthenticated);
        }
    }

    [Fact]
    public async Task A_request_that_makes_no_sense_is_refused()
    {
        var mug = await app.NewAdmin().CountedAsync();
        Func<Task>[] calls =
        [
            () => app.Inventory().ReleaseAsync(new ReleaseRequest { OrderId = "nonsense" }, cancellationToken: Ct).ResponseAsync,
            () => app.Inventory().ReserveAsync(new ReserveRequest { OrderId = Guid.NewGuid().ToString() }, cancellationToken: Ct).ResponseAsync,
            () => app.Inventory().KeepAsync(new KeepRequest { OrderId = Guid.NewGuid().ToString() }, cancellationToken: Ct).ResponseAsync,
            () => app.ReserveAsync(Guid.NewGuid(), Hold),
            () => app.ReserveAsync(Guid.NewGuid(), Hold, (mug, 0)),
            () => app.ReserveAsync(Guid.NewGuid(), Hold, (mug, 1), (mug, 1)),
            () => app.Inventory().GetAvailabilityAsync(new GetAvailabilityRequest { ProductIds = { "nonsense" } }, cancellationToken: Ct).ResponseAsync,
            () => app.Inventory().GetAvailabilityAsync(
                new GetAvailabilityRequest { ProductIds = { Enumerable.Range(0, 101).Select(_ => Guid.NewGuid().ToString()) } }, cancellationToken: Ct).ResponseAsync,
        ];

        foreach (var call in calls) (await Should.ThrowAsync<RpcException>(call)).StatusCode.ShouldBe(StatusCode.InvalidArgument);
    }
}
