using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.UnitTests.Domain.Catalog;

public class ReservationTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Counts_until_its_deadline_or_release()
    {
        var reservation = Hold(3);

        IsActive(reservation, Now).ShouldBeTrue();
        IsActive(reservation, Now.AddMinutes(20)).ShouldBeFalse();

        reservation.Release();
        reservation.Release();
        IsActive(reservation, Now).ShouldBeFalse();
    }

    [Fact]
    public void Is_consumed_once_even_past_its_deadline_and_then_counts_as_sold_instead_of_held()
    {
        var reservation = Hold(3);
        var late = Now.AddMinutes(20);
        IsSold(reservation, Now).ShouldBeTrue();
        IsSold(reservation, late).ShouldBeFalse();

        reservation.Consume().ShouldBeTrue();
        reservation.Consume().ShouldBeFalse();
        reservation.Release();

        reservation.State.ShouldBe(ReservationState.Consumed);
        IsActive(reservation, Now).ShouldBeFalse();
        IsSold(reservation, late).ShouldBeTrue();
    }

    [Fact]
    public void A_released_one_cannot_be_consumed()
    {
        var reservation = Hold(3);
        reservation.Release();

        reservation.Consume().ShouldBeFalse();

        reservation.State.ShouldBe(ReservationState.Released);
        IsSold(reservation, Now).ShouldBeFalse();
    }

    [Fact]
    public void Needs_a_quantity() => Should.Throw<DomainRuleViolation>(() => Hold(0));

    [Theory]
    [InlineData(10, 0, 10)]
    [InlineData(10, 4, 6)]
    [InlineData(2, 4, 0)]
    public void Availability_is_stock_less_reserved_and_never_negative(int stock, int reserved, int expected) =>
        Availability.Of(stock, reserved).ShouldBe(expected);

    private static Reservation Hold(int quantity) => Reservation.Hold(CheckoutId.New(), AccountId.From(Guid.NewGuid()), VariantId.New(), quantity, null, Now.AddMinutes(20));

    private static bool IsActive(Reservation reservation, DateTimeOffset at) => Reservation.ActiveAt(at).Compile()(reservation);

    private static bool IsSold(Reservation reservation, DateTimeOffset at) => Reservation.SoldAt(at).Compile()(reservation);
}
