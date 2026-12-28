using MicroCommerce.Domain.Buying;
using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.UnitTests.Domain.Buying;

public class OrderTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);
    private static readonly DeliveryAddress Address = new("Bea Buyer", "0901 234 567", "12 Lê Lợi", "Bến Thành", "Hồ Chí Minh");

    [Fact]
    public void Placing_adds_up_the_lines_and_one_flat_shipping_fee()
    {
        var order = Place(Line(100_000, 2), Line(50_000, 1));

        order.ItemsTotal.Value.ShouldBe(250_000);
        order.ShippingFee.Value.ShouldBe(30_000);
        order.Total.Value.ShouldBe(280_000);
        order.Lines.Select(l => (l.ProductName, l.UnitPrice.Value, l.Quantity)).ShouldBe([("Mug", 100_000L, 2), ("Mug", 50_000L, 1)]);
        order.Status.ShouldBe(OrderStatus.AwaitingPayment);
        order.ExpiresAt.ShouldBe(Now.AddMinutes(15));
    }

    [Fact]
    public void An_order_needs_a_line() => Should.Throw<DomainRuleViolation>(() => Place());

    [Fact]
    public void A_total_beyond_the_largest_amount_is_refused() =>
        Should.Throw<DomainRuleViolation>(() => Place(Line(Money.MaxValue, 99)));

    [Fact]
    public void Cancelling_twice_is_the_same_as_once()
    {
        var order = Place(Line(1_000, 1));

        order.Cancel();
        order.Cancel();

        order.Status.ShouldBe(OrderStatus.Cancelled);
    }

    [Fact]
    public void The_first_payment_counts_and_the_order_stays_paid()
    {
        var order = PlaceOne();

        order.Pay(Now.AddMinutes(1)).ShouldBeTrue();
        var version = order.Version;
        order.Pay(Now.AddMinutes(2)).ShouldBeTrue();
        order.Cancel();

        (order.Status, order.PaidAt, order.Version).ShouldBe((OrderStatus.Paid, Now.AddMinutes(1), version));
    }

    [Fact]
    public void A_cancelled_order_refuses_the_money()
    {
        var order = PlaceOne();
        order.Cancel();

        order.Pay(Now.AddMinutes(1)).ShouldBeFalse();

        (order.Status, order.PaidAt).ShouldBe((OrderStatus.Cancelled, null));
    }

    [Fact]
    public void Only_a_paid_order_is_delivered_and_only_once()
    {
        var order = PlaceOne();
        Should.Throw<DomainRuleViolation>(() => order.Deliver(Now));
        order.Pay(Now.AddMinutes(1));

        order.Deliver(Now.AddDays(1));
        var version = order.Version;
        order.Deliver(Now.AddDays(2));
        order.Pay(Now.AddDays(2)).ShouldBeTrue();
        order.Cancel();

        (order.Status, order.DeliveredAt, order.Version).ShouldBe((OrderStatus.Delivered, Now.AddDays(1), version));
    }

    [Fact]
    public void A_cancelled_order_is_never_delivered()
    {
        var order = PlaceOne();
        order.Cancel();

        Should.Throw<DomainRuleViolation>(() => order.Deliver(Now));
        order.Status.ShouldBe(OrderStatus.Cancelled);
    }

    private static Order PlaceOne() => Place(Line(1_000, 1));

    private static Order Place(params PurchaseLine[] lines) =>
        Order.Place(OrderId.New(), AccountId.From(Guid.NewGuid()), Address, lines, Money.From(30_000), Now, TimeSpan.FromMinutes(15));

    private static PurchaseLine Line(long price, int quantity) => new(ProductId.New(), "Mug", Money.From(price), quantity);
}

public class DeliveryAddressTests
{
    [Fact]
    public void Trims_its_parts()
    {
        var address = new DeliveryAddress(" Bea ", " +84 90-123.4567 ", " 12 Lê Lợi ", " Bến Thành ", "Hà Nội");

        address.ShouldBe(new DeliveryAddress("Bea", "+84 90-123.4567", "12 Lê Lợi", "Bến Thành", "Hà Nội"));
    }

    [Theory]
    [InlineData("", "0901234567", "Street", "Ward", "Hà Nội")]
    [InlineData("Bea", "0901234567", " ", "Ward", "Hà Nội")]
    [InlineData("Bea", "0901234567", "Street", "", "Hà Nội")]
    [InlineData("Bea", "0901234567", "Street", "Ward", "Bình Dương")]
    [InlineData("Bea", "123", "Street", "Ward", "Hà Nội")]
    [InlineData("Bea", "call me", "Street", "Ward", "Hà Nội")]
    [InlineData("Bea", "090+1234567", "Street", "Ward", "Hà Nội")]
    public void A_missing_or_unknown_part_is_refused(string name, string phone, string street, string ward, string province) =>
        Should.Throw<DomainRuleViolation>(() => new DeliveryAddress(name, phone, street, ward, province));

    [Fact]
    public void There_are_34_distinct_provinces() => DeliveryAddress.Provinces.Distinct().Count().ShouldBe(34);
}
