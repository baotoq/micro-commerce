using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;
using MicroCommerce.Domain.Traffic;

namespace MicroCommerce.UnitTests.Domain.Traffic;

public class ProductViewTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 9, 0, 0, TimeSpan.Zero);
    private readonly ProductId _product = ProductId.New();
    private readonly MerchantId _merchant = MerchantId.New();

    [Fact]
    public void A_visitors_view_is_recorded_with_the_keyword_that_led_to_it()
    {
        var view = ProductView.Record(_product, _merchant, visitorsMerchantId: null, SearchKeyword.From("mug"), Now).ShouldNotBeNull();

        (view.ProductId, view.MerchantId, view.ViewedAt, view.SearchKeyword).ShouldBe((_product, _merchant, Now, SearchKeyword.From("mug")));
    }

    [Fact]
    public void Another_merchants_view_is_recorded() =>
        ProductView.Record(_product, _merchant, MerchantId.New(), null, Now).ShouldNotBeNull();

    [Fact]
    public void A_merchants_view_of_its_own_product_is_not() =>
        ProductView.Record(_product, _merchant, _merchant, null, Now).ShouldBeNull();
}
