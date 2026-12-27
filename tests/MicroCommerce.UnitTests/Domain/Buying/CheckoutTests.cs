using MicroCommerce.Domain.Buying;
using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.UnitTests.Domain.Buying;

public class CheckoutTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);
    private static readonly DeliveryAddress Address = new("Bea Buyer", "0901 234 567", "12 Lê Lợi", "Bến Thành", "Hồ Chí Minh");

    [Fact]
    public void Placing_groups_lines_by_merchant_with_a_shipping_fee_each()
    {
        var (first, second) = (MerchantId.New(), MerchantId.New());

        var checkout = Place(Line(first, 100_000, 2), Line(second, 50_000, 1), Line(first, 10_000, 3));

        checkout.Merchants.Select(m => (m.MerchantId, m.Subtotal.Value, m.ShippingFee.Value))
            .ShouldBe([(first, 230_000L, 30_000L), (second, 50_000L, 30_000L)]);
        checkout.ItemsTotal.Value.ShouldBe(280_000);
        checkout.ShippingTotal.Value.ShouldBe(60_000);
        checkout.Total.Value.ShouldBe(340_000);
        checkout.Lines.Count.ShouldBe(3);
        checkout.Status.ShouldBe(CheckoutStatus.AwaitingPayment);
        checkout.ExpiresAt.ShouldBe(Now.AddMinutes(15));
    }

    [Fact]
    public void A_checkout_needs_a_line() => Should.Throw<DomainRuleViolation>(() => Place());

    [Fact]
    public void A_total_beyond_the_largest_amount_is_refused() =>
        Should.Throw<DomainRuleViolation>(() => Place(Line(MerchantId.New(), Money.MaxValue, 99)));

    [Fact]
    public void A_voucher_reduces_only_its_own_merchants_order_lines()
    {
        var (first, second) = (MerchantId.New(), MerchantId.New());
        var voucher = VoucherOf(first, 100_000);

        var checkout = PlaceWith([voucher], Line(first, 150_000, 2), Line(second, 50_000, 1));

        checkout.Merchants.Select(m => (m.Subtotal.Value, m.Discount?.Value, m.VoucherId, m.VoucherCode?.Value))
            .ShouldBe([(300_000L, 100_000L, voucher.Id, "TET2027"), (50_000L, (long?)null, (VoucherId?)null, (string?)null)]);
        (checkout.ItemsTotal.Value, checkout.DiscountTotal?.Value, checkout.Total.Value).ShouldBe((350_000, 100_000, 310_000));
    }

    [Fact]
    public void The_shipping_fee_is_always_paid()
    {
        var merchant = MerchantId.New();

        var checkout = PlaceWith([VoucherOf(merchant, 100_000)], Line(merchant, 20_000, 1));

        (checkout.DiscountTotal?.Value, checkout.Total.Value).ShouldBe((20_000, 30_000));
    }

    [Fact]
    public void Takes_at_most_one_voucher_per_merchant_and_only_of_merchants_in_it()
    {
        var merchant = MerchantId.New();

        Should.Throw<DomainRuleViolation>(() => PlaceWith([VoucherOf(merchant, 1), VoucherOf(merchant, 2)], Line(merchant, 1_000, 1)));
        Should.Throw<DomainRuleViolation>(() => PlaceWith([VoucherOf(MerchantId.New(), 1)], Line(merchant, 1_000, 1)));
    }

    [Fact]
    public void An_expired_checkout_no_longer_uses_its_voucher()
    {
        var checkout = Place(Line(MerchantId.New(), 1_000, 1));
        var counts = Checkout.CountsAsVoucherUse.Compile();
        counts(checkout).ShouldBeTrue();

        checkout.Expire();

        counts(checkout).ShouldBeFalse();
    }

    [Fact]
    public void Expiring_twice_is_the_same_as_once()
    {
        var checkout = Place(Line(MerchantId.New(), 1_000, 1));

        checkout.Expire();
        checkout.Expire();

        checkout.Status.ShouldBe(CheckoutStatus.Expired);
    }

    private static Checkout Place(params PurchaseLine[] lines) => PlaceWith([], lines);

    private static Checkout PlaceWith(IReadOnlyList<Voucher> vouchers, params PurchaseLine[] lines) =>
        Checkout.Place(CheckoutId.New(), AccountId.From(Guid.NewGuid()), Address, lines, Money.From(30_000), Now, TimeSpan.FromMinutes(15), vouchers);

    private static Voucher VoucherOf(MerchantId merchant, long amount) => Voucher.Create(VoucherId.New(), merchant, new VoucherTerms(
        VoucherCode.From("TET2027"), VoucherDiscount.OfAmount(Money.From(amount)), null, Now, Now.AddDays(1), 10, 1), Now);

    private static PurchaseLine Line(MerchantId merchant, long price, int quantity) =>
        new(merchant, "Sunny Mugs", ProductId.New(), VariantId.New(), "Mug", ["Red"], Money.From(price), quantity);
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
