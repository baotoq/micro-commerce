using MicroCommerce.Domain.Buying;
using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.UnitTests.Domain.Buying;

public class CartTests
{
    private readonly Cart _cart = Cart.For(AccountId.From(Guid.NewGuid()));

    [Fact]
    public void Adding_the_same_variant_twice_sums_the_quantity()
    {
        var variant = VariantId.New();

        _cart.Add(variant, 2);
        _cart.Add(variant, 3);

        _cart.Lines.ShouldHaveSingleItem().Quantity.ShouldBe(5);
        _cart.Version.ShouldBe(2);
    }

    [Fact]
    public void Lines_keep_the_order_they_were_added_in()
    {
        var (a, b, c) = (VariantId.New(), VariantId.New(), VariantId.New());
        _cart.Add(a, 1);
        _cart.Add(b, 1);
        _cart.Remove(a);
        _cart.Add(c, 1);
        _cart.Add(a, 1);

        _cart.Lines.Select(l => l.VariantId).ShouldBe([b, c, a]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(100)]
    public void A_quantity_outside_1_to_99_is_refused(int quantity)
    {
        var variant = VariantId.New();
        Should.Throw<DomainRuleViolation>(() => _cart.Add(variant, quantity));

        _cart.Add(variant, 1);
        Should.Throw<DomainRuleViolation>(() => _cart.SetQuantity(variant, quantity));
        _cart.Lines.ShouldHaveSingleItem().Quantity.ShouldBe(1);
    }

    [Fact]
    public void Adding_past_99_in_total_is_refused_and_changes_nothing()
    {
        var variant = VariantId.New();
        _cart.Add(variant, 60);

        Should.Throw<DomainRuleViolation>(() => _cart.Add(variant, 40));

        _cart.Lines.ShouldHaveSingleItem().Quantity.ShouldBe(60);
    }

    [Fact]
    public void A_51st_line_is_refused()
    {
        for (var i = 0; i < Cart.MaxLines; i++) _cart.Add(VariantId.New(), 1);

        Should.Throw<DomainRuleViolation>(() => _cart.Add(VariantId.New(), 1));
    }

    [Fact]
    public void Changing_a_line_the_cart_does_not_have_reports_it_and_keeps_the_version()
    {
        _cart.SetQuantity(VariantId.New(), 1).ShouldBeFalse();
        _cart.Remove(VariantId.New()).ShouldBeFalse();
        _cart.Version.ShouldBe(0);
    }

    [Fact]
    public void Emptying_removes_every_line_and_bumps_the_version()
    {
        _cart.Add(VariantId.New(), 1);

        _cart.Empty();

        _cart.Lines.ShouldBeEmpty();
        _cart.Version.ShouldBe(2);
    }
}
