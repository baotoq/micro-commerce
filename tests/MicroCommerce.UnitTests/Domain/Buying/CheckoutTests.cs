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

    [Fact]
    public void The_right_amount_in_time_pays_the_checkout_once()
    {
        var checkout = PlaceOne();
        var attempt = checkout.StartAttempt(PaymentAttemptId.New(), Now);

        checkout.ConfirmAttempt(attempt.Id, checkout.Total, Now.AddMinutes(1));
        checkout.ConfirmAttempt(attempt.Id, checkout.Total, Now.AddMinutes(2));
        checkout.FailAttempt(attempt.Id);
        checkout.Expire();

        checkout.Status.ShouldBe(CheckoutStatus.Paid);
        checkout.PaidAt.ShouldBe(Now.AddMinutes(1));
        attempt.Status.ShouldBe(PaymentAttemptStatus.Succeeded);
        checkout.Refunds.ShouldBeEmpty();
        checkout.CanBePaid(Now.AddMinutes(3)).ShouldBeFalse();
        Should.Throw<DomainRuleViolation>(() => checkout.StartAttempt(PaymentAttemptId.New(), Now.AddMinutes(3)));
    }

    [Fact]
    public void A_failed_attempt_can_be_repeated_until_the_window_closes()
    {
        var checkout = PlaceOne();
        var first = checkout.StartAttempt(PaymentAttemptId.New(), Now);
        checkout.FailAttempt(first.Id);
        var second = checkout.StartAttempt(PaymentAttemptId.New(), Now.AddMinutes(1));
        checkout.StartAttempt(PaymentAttemptId.New(), Now.AddMinutes(2));

        checkout.Attempts.Select(a => a.Status)
            .ShouldBe([PaymentAttemptStatus.Failed, PaymentAttemptStatus.Abandoned, PaymentAttemptStatus.InProgress]);
        checkout.FailAttempt(second.Id);
        second.Status.ShouldBe(PaymentAttemptStatus.Abandoned);
        checkout.Status.ShouldBe(CheckoutStatus.AwaitingPayment);
        checkout.ExpiresAt.ShouldBe(Now.AddMinutes(15));
        Should.Throw<DomainRuleViolation>(() => checkout.StartAttempt(PaymentAttemptId.New(), checkout.ExpiresAt));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_first_confirmed_attempt_counts_even_if_it_was_abandoned_or_reported_as_failed(bool failed)
    {
        var checkout = PlaceOne();
        var first = checkout.StartAttempt(PaymentAttemptId.New(), Now);
        if (failed) checkout.FailAttempt(first.Id);
        var second = checkout.StartAttempt(PaymentAttemptId.New(), Now.AddMinutes(1));

        checkout.ConfirmAttempt(first.Id, checkout.Total, Now.AddMinutes(2));
        checkout.ConfirmAttempt(second.Id, checkout.Total, Now.AddMinutes(3));

        (first.Status, second.Status).ShouldBe((PaymentAttemptStatus.Succeeded, PaymentAttemptStatus.Abandoned));
        var refund = checkout.Refunds.ShouldHaveSingleItem();
        (refund.AttemptId, refund.Amount, refund.Cause).ShouldBe((second.Id, checkout.Total, RefundCause.AlreadyPaid));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Money_after_the_window_is_refunded_once_whether_or_not_the_expiry_ran(bool expired)
    {
        var checkout = PlaceOne();
        var attempt = checkout.StartAttempt(PaymentAttemptId.New(), Now);
        if (expired) checkout.Expire();

        checkout.ConfirmAttempt(attempt.Id, checkout.Total, checkout.ExpiresAt);
        checkout.ConfirmAttempt(attempt.Id, checkout.Total, checkout.ExpiresAt.AddMinutes(1));

        checkout.Status.ShouldBe(CheckoutStatus.Expired);
        checkout.PaidAt.ShouldBeNull();
        var refund = checkout.Refunds.ShouldHaveSingleItem();
        (refund.Amount, refund.Cause, refund.CompletedAt).ShouldBe((checkout.Total, RefundCause.CheckoutExpired, null));

        checkout.CompleteRefund(refund.Id, Now.AddHours(1));
        checkout.CompleteRefund(refund.Id, Now.AddHours(2));
        refund.CompletedAt.ShouldBe(Now.AddHours(1));
    }

    [Fact]
    public void A_wrong_amount_is_refunded_and_pays_nothing()
    {
        var checkout = PlaceOne();
        var attempt = checkout.StartAttempt(PaymentAttemptId.New(), Now);

        checkout.ConfirmAttempt(attempt.Id, Money.From(5), Now.AddMinutes(1));

        attempt.Status.ShouldBe(PaymentAttemptStatus.Failed);
        checkout.CanBePaid(Now.AddMinutes(1)).ShouldBeTrue();
        var refund = checkout.Refunds.ShouldHaveSingleItem();
        (refund.Amount.Value, refund.Cause).ShouldBe((5, RefundCause.WrongAmount));
    }

    [Fact]
    public void Paying_takes_the_total_after_the_discount()
    {
        var merchant = MerchantId.New();
        var checkout = PlaceWith([VoucherOf(merchant, 400)], Line(merchant, 1_000, 1));
        var attempt = checkout.StartAttempt(PaymentAttemptId.New(), Now);

        checkout.ConfirmAttempt(attempt.Id, Money.From(30_600), Now.AddMinutes(1));

        checkout.Status.ShouldBe(CheckoutStatus.Paid);
        checkout.Refunds.ShouldBeEmpty();
    }

    private static Checkout PlaceOne() => Place(Line(MerchantId.New(), 1_000, 1));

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
