using MicroCommerce.ApiService.Features.Catalog.AdminProducts;

namespace MicroCommerce.UnitTests.Features.Catalog;

public class ProductRequestValidatorTests
{
    private readonly CreateProductValidator _create = new();
    private readonly UpdateProductValidator _update = new();

    internal static CreateProductRequest Request(
        string? name = "Ceramic coffee mug",
        string? description = "350 ml",
        Guid? categoryId = null,
        long? price = 120_000,
        int? stock = 10) =>
        new(name!, description, categoryId ?? Guid.NewGuid(), price, stock);

    [Fact]
    public void A_simple_product_is_valid() => _create.Validate(Request()).IsValid.ShouldBeTrue();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Name_is_required(string? name) => Errors(Request(name: name)).ShouldBe(["Name"]);

    [Fact]
    public void Name_and_description_have_maximum_lengths()
    {
        Errors(Request(name: new string('n', 201))).ShouldBe(["Name"]);
        Errors(Request(description: new string('d', 5001))).ShouldBe(["Description"]);
    }

    [Fact]
    public void Category_is_required() => Errors(Request(categoryId: Guid.Empty)).ShouldBe(["CategoryId"]);

    [Theory]
    [InlineData(0L)]
    [InlineData(-5L)]
    [InlineData(9_007_199_254_740_992L)]
    [InlineData(null)]
    public void Price_must_be_above_zero_and_javascript_safe(long? price) =>
        Errors(Request(price: price)).ShouldBe(["Price"]);

    [Theory]
    [InlineData(-1)]
    [InlineData(null)]
    public void Stock_must_not_be_missing_or_negative(int? stock) => Errors(Request(stock: stock)).ShouldBe(["Stock"]);

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public void An_update_needs_the_version_it_was_based_on(int? version)
    {
        var request = Request();
        var update = new UpdateProductRequest(Guid.NewGuid(), request.Name, request.Description, request.CategoryId, request.Price, request.Stock, version);

        _update.Validate(update).Errors.Select(e => e.PropertyName).Distinct().ShouldBe(["Version"]);
    }

    internal List<string> Errors(CreateProductRequest request) =>
        _create.Validate(request).Errors.Select(e => e.PropertyName).Distinct().ToList();
}
