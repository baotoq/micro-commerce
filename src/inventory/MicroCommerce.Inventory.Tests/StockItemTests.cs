using MicroCommerce.Inventory.Domain;
using MicroCommerce.ServiceDefaults;

namespace MicroCommerce.Inventory.Tests;

public class StockItemTests
{
    [Fact]
    public void Every_change_is_a_new_version()
    {
        var item = StockItem.Count(ProductId.New(), 5);
        var counted = item.Version;
        counted.ShouldBeGreaterThan(0);

        item.Set(5);
        item.Version.ShouldBe(counted + 1);

        item.Deduct(2);
        (item.Stock, item.Version).ShouldBe((3, counted + 2));
    }

    [Fact]
    public void Selling_more_than_there_is_leaves_none()
    {
        var item = StockItem.Count(ProductId.New(), 2);

        item.Deduct(3);

        item.Stock.ShouldBe(0);
    }

    [Fact]
    public void Stock_is_never_below_zero() => Should.Throw<DomainRuleViolationException>(() => StockItem.Count(ProductId.New(), -1));

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void A_sale_has_a_quantity(int quantity) =>
        Should.Throw<DomainRuleViolationException>(() => StockItem.Count(ProductId.New(), 5).Deduct(quantity));
}
