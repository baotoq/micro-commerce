using System.Net;

namespace MicroCommerce.IntegrationTests;

/// <summary>
/// Services are killed in the middle of a purchase, and the real ones must put it right (037, "The purchase"). Whatever
/// happens, an Order ends as Paid with its unit gone from stock, or as Cancelled with the unit back and no money kept.
/// </summary>
public class CrashTests(AppHostFixture fixture)
{
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(30);

    /// <summary>The payment window, the minute that Checkout waits for Payment after it (042 FR-005), and some room.</summary>
    private static readonly TimeSpan WindowAndPatience = AppHostFixture.PaymentWindow + TimeSpan.FromSeconds(90);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Payment_is_away_when_the_order_is_placed_and_the_buyer_pays_once_it_is_back()
    {
        var purchase = await Purchase.BeginAsync(fixture, stock: 3, Ct);
        await fixture.CrashAsync("payment", Ct);

        await purchase.PlaceAsync();
        await fixture.BringBackAsync("payment", Ct);
        await purchase.PayAsync();

        await purchase.BecomesAsync("Paid", Soon);
        await purchase.StockBecomesAsync(stock: 2, reserved: 0, Soon);
    }

    [Fact]
    public async Task Payment_crashes_before_the_provider_confirms_and_the_order_is_still_paid()
    {
        var purchase = await Purchase.BeginAsync(fixture, stock: 3, Ct);
        await purchase.PlaceAsync();
        await purchase.PayAsync(confirmedAfter: TimeSpan.FromSeconds(3), confirmations: 2);

        await fixture.CrashAsync("payment", Ct);
        await fixture.BringBackAsync("payment", Ct);

        await purchase.BecomesAsync("Paid", Soon);
        await purchase.StockBecomesAsync(stock: 2, reserved: 0, Soon);
        (await purchase.PaymentAsync()).Refunds.ShouldBeEmpty();
    }

    [Fact]
    public async Task Payment_stays_away_so_the_order_is_cancelled_and_money_that_comes_later_goes_back()
    {
        var purchase = await Purchase.BeginAsync(fixture, stock: 3, Ct);
        await purchase.PlaceAsync();
        await purchase.PayAsync(confirmedAfter: TimeSpan.FromSeconds(3));
        await fixture.CrashAsync("payment", Ct);

        await purchase.BecomesAsync("Cancelled", WindowAndPatience);
        await purchase.StockBecomesAsync(stock: 3, reserved: 0, Soon);

        await fixture.BringBackAsync("payment", Ct);
        await purchase.IsRefundedAsync("TooLate");
        (await purchase.OrderAsync()).Status.ShouldBe("Cancelled");
    }

    [Fact]
    public async Task Inventory_is_away_so_no_order_is_placed_and_the_cart_stays()
    {
        var purchase = await Purchase.BeginAsync(fixture, stock: 3, Ct);
        await fixture.CrashAsync("inventory", Ct);

        (await purchase.TryToPlaceAsync()).StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);

        await fixture.BringBackAsync("inventory", Ct);
        (await purchase.InCartAsync()).ShouldBe(1);
        (await purchase.StockAsync()).ShouldBe(new(Stock: 3, Reserved: 0));

        await purchase.PlaceAsync(patience: Soon);
        await purchase.PayAsync();
        await purchase.BecomesAsync("Paid", Soon);
    }

    [Fact]
    public async Task Inventory_is_away_when_the_money_arrives_and_the_unit_leaves_stock_once_later()
    {
        var purchase = await Purchase.BeginAsync(fixture, stock: 3, Ct);
        await purchase.PlaceAsync();
        await fixture.CrashAsync("inventory", Ct);

        await purchase.PayAsync();
        await purchase.BecomesAsync("Paid", Soon);

        await fixture.BringBackAsync("inventory", Ct);
        await purchase.StockBecomesAsync(stock: 2, reserved: 0, Soon);
    }

    [Fact]
    public async Task Checkout_is_away_while_the_buyer_pays_and_the_window_closes_and_the_order_is_still_paid()
    {
        var purchase = await Purchase.BeginAsync(fixture, stock: 3, Ct);
        await purchase.PlaceAsync();
        await purchase.PayAsync(confirmedAfter: TimeSpan.FromSeconds(3));
        await fixture.CrashAsync("checkout", Ct);

        await purchase.EventuallyAsync("Payment has the money", Soon, async () => (await purchase.PaymentAsync()).PaidAt is not null);
        var left = purchase.Placed.ExpiresAt + AppHostFixture.ReservationGrace - DateTimeOffset.UtcNow;
        await Task.Delay(left + TimeSpan.FromSeconds(1), Ct);
        // Nobody else can buy the paid unit, however long Checkout is away.
        (await purchase.StockAsync()).ShouldBe(new(Stock: 3, Reserved: 1));
        await fixture.BringBackAsync("checkout", Ct);

        await purchase.BecomesAsync("Paid", Soon);
        await purchase.StockBecomesAsync(stock: 2, reserved: 0, Soon);
        (await purchase.PaymentAsync()).Refunds.ShouldBeEmpty();
    }
}
