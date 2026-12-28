using FastEndpoints;
using MicroCommerce.ApiService.Features.Accounts;
using MicroCommerce.Domain.Catalog;

namespace MicroCommerce.ApiService.Features.Catalog.AdminProducts;

/// <summary>An Admin adds a Product. It starts as Draft.</summary>
public sealed class CreateProductEndpoint(
    AdminCatalog catalog,
    TimeProvider timeProvider,
    ILogger<CreateProductEndpoint> logger) : Endpoint<CreateProductRequest, AdminProductResponse>
{
    public override void Configure()
    {
        Post("/products");
        Group<AdminGroup>();
        Summary(s =>
        {
            s.Summary = "Create a Product (Draft)";
            s.Responses[201] = "The Product was created as Draft.";
            s.Responses[400] = "A field is invalid, or categoryId isn't an existing leaf Category.";
            s.Responses[401] = "Not signed in.";
            s.Responses[403] = "Not an Admin.";
        });
    }

    public override async Task HandleAsync(CreateProductRequest req, CancellationToken ct)
    {
        var categoryId = CategoryId.From(req.CategoryId);
        var product = Product.Create(
            ProductId.New(), req.Name, req.Description, categoryId, Money.From(req.Price!.Value), req.Stock!.Value, timeProvider.GetUtcNow());

        if (!await ProductEndpointSupport.SaveInLeafAsync(catalog.Db, categoryId, () => catalog.Db.Products.Add(product), ct))
        {
            AddError(r => r.CategoryId, ProductEndpointSupport.NotALeaf);
            await Send.ErrorsAsync(cancellation: ct);
            return;
        }

        logger.LogInformation("Product {ProductId} created", product.Id);
        HttpContext.Response.Headers.Location = $"/api/admin/products/{product.Id.Value}";
        await Send.ResponseAsync(await catalog.ToResponseAsync(product, ct), StatusCodes.Status201Created, ct);
    }
}
