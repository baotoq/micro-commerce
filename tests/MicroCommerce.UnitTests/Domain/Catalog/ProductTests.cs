using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.UnitTests.Domain.Catalog;

public class ProductTests
{
    internal static readonly DateTimeOffset Now = new(2026, 11, 5, 9, 0, 0, TimeSpan.Zero);
    internal static readonly CategoryId Kitchen = CategoryId.New();

    internal static Product Simple(string name = "Ceramic coffee mug", string? description = "350 ml", int stock = 10) =>
        Product.Create(ProductId.New(), name, description, Kitchen, Money.From(120_000), stock, Now);

    [Fact]
    public void A_new_product_is_a_draft_at_version_1_without_images()
    {
        var product = Product.Create(ProductId.New(), "  Ceramic coffee mug ", "350 ml", Kitchen, Money.From(120_000), 10, Now);

        product.Name.ShouldBe("Ceramic coffee mug");
        product.Description.ShouldBe("350 ml");
        product.CategoryId.ShouldBe(Kitchen);
        product.Status.ShouldBe(ProductStatus.Draft);
        product.Version.ShouldBe(1);
        product.CreatedAt.ShouldBe(Now);
        product.Images.ShouldBeEmpty();
        product.Price.ShouldBe(Money.From(120_000));
        product.Stock.ShouldBe(10);
    }

    [Fact]
    public void Publishing_and_unpublishing_move_the_status_and_the_version()
    {
        var product = Simple();

        product.Publish();
        product.Status.ShouldBe(ProductStatus.Published);
        product.Version.ShouldBe(2);

        product.Unpublish();
        product.Status.ShouldBe(ProductStatus.Draft);
        product.Version.ShouldBe(3);
    }

    [Theory]
    [InlineData(10, 4, 6)]
    [InlineData(2, 4, 0)]
    public void Sold_units_leave_stock_but_never_below_zero(int stock, int sold, int left)
    {
        var product = Simple(stock: stock);

        product.DeductStock(sold);

        product.Stock.ShouldBe(left);
        product.Version.ShouldBe(2);
    }

    [Fact]
    public void Selling_nothing_is_refused() => Should.Throw<DomainRuleViolation>(() => Simple().DeductStock(0));

    [Fact]
    public void Publishing_twice_or_unpublishing_a_draft_changes_nothing()
    {
        var product = Simple();
        product.Unpublish();
        product.Version.ShouldBe(1);

        product.Publish();
        product.Publish();

        product.Status.ShouldBe(ProductStatus.Published);
        product.Version.ShouldBe(2);
    }

    [Fact]
    public void Editing_keeps_the_status_and_bumps_the_version()
    {
        var product = Simple();
        product.Publish();
        var bedding = CategoryId.New();

        product.Edit("Big mug", null, bedding, Money.From(150_000), 3);

        product.Name.ShouldBe("Big mug");
        product.Description.ShouldBeNull();
        product.CategoryId.ShouldBe(bedding);
        product.Status.ShouldBe(ProductStatus.Published);
        product.Version.ShouldBe(3);
        product.Price.ShouldBe(Money.From(150_000));
        product.Stock.ShouldBe(3);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void A_blank_name_is_refused(string name) => Should.Throw<DomainRuleViolation>(() => Simple(name: name));

    [Fact]
    public void A_name_is_at_most_200_characters()
    {
        Simple(name: new string('n', 200)).Name.Length.ShouldBe(200);
        Should.Throw<DomainRuleViolation>(() => Simple(name: new string('n', 201)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void A_blank_description_becomes_null(string? description) => Simple(description: description).Description.ShouldBeNull();

    [Fact]
    public void A_description_is_at_most_5000_characters() =>
        Should.Throw<DomainRuleViolation>(() => Simple(description: new string('d', 5001)));

    [Fact]
    public void Negative_stock_is_refused() => Should.Throw<DomainRuleViolation>(() => Simple(stock: -1));

    [Fact]
    public void Zero_stock_is_allowed() => Simple(stock: 0).Stock.ShouldBe(0);
}
