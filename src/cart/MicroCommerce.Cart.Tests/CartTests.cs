using MicroCommerce.Carts.Domain;
using MicroCommerce.ServiceDefaults;

namespace MicroCommerce.Carts.Tests;

public class CartTests
{
    private readonly Cart _cart = Cart.For(AccountId.From(Guid.NewGuid()));

    [Fact]
    public void Adding_the_same_product_twice_sums_the_quantity()
    {
        var product = ProductId.New();

        _cart.Add(product, 2);
        _cart.Add(product, 3);

        _cart.Lines.ShouldHaveSingleItem().Quantity.ShouldBe(5);
        _cart.Version.ShouldBe(2);
    }

    [Fact]
    public void Lines_keep_the_order_they_were_added_in()
    {
        var (a, b, c) = (ProductId.New(), ProductId.New(), ProductId.New());
        _cart.Add(a, 1);
        _cart.Add(b, 1);
        _cart.Remove(a);
        _cart.Add(c, 1);
        _cart.Add(a, 1);

        _cart.Lines.Select(l => l.ProductId).ShouldBe([b, c, a]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(100)]
    public void A_quantity_outside_1_to_99_is_refused(int quantity)
    {
        var product = ProductId.New();
        Should.Throw<DomainRuleViolationException>(() => _cart.Add(product, quantity));

        _cart.Add(product, 1);
        Should.Throw<DomainRuleViolationException>(() => _cart.SetQuantity(product, quantity));
        _cart.Lines.ShouldHaveSingleItem().Quantity.ShouldBe(1);
    }

    [Fact]
    public void Adding_past_99_in_total_is_refused_and_changes_nothing()
    {
        var product = ProductId.New();
        _cart.Add(product, 60);

        Should.Throw<DomainRuleViolationException>(() => _cart.Add(product, 40));

        _cart.Lines.ShouldHaveSingleItem().Quantity.ShouldBe(60);
    }

    [Fact]
    public void A_51st_line_is_refused()
    {
        for (var i = 0; i < Cart.MaxLines; i++) _cart.Add(ProductId.New(), 1);

        Should.Throw<DomainRuleViolationException>(() => _cart.Add(ProductId.New(), 1));
    }

    [Fact]
    public void Changing_a_line_the_cart_does_not_have_reports_it_and_keeps_the_version()
    {
        _cart.SetQuantity(ProductId.New(), 1).ShouldBeFalse();
        _cart.Remove(ProductId.New()).ShouldBeFalse();
        _cart.Version.ShouldBe(0);
    }

    [Fact]
    public void A_purchase_takes_only_what_was_bought()
    {
        var (gone, addedSince, notBought) = (ProductId.New(), ProductId.New(), ProductId.New());
        _cart.Add(gone, 1);
        _cart.Add(addedSince, 5);
        _cart.Add(notBought, 1);

        _cart.RemovePurchase([(gone, 2), (addedSince, 2), (ProductId.New(), 1)]);

        _cart.Lines.Select(l => (l.ProductId, l.Quantity)).ShouldBe([(addedSince, 3), (notBought, 1)]);
        _cart.Version.ShouldBe(4);
    }

    [Fact]
    public void The_domain_uses_no_framework() => DomainRules.Violations(typeof(Cart)).ShouldBeEmpty();
}
