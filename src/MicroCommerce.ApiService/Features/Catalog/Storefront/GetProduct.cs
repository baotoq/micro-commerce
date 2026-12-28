using FastEndpoints;
using MicroCommerce.ApiService.Features.Catalog.AdminProducts;
using MicroCommerce.ApiService.Features.Catalog.Data;
using MicroCommerce.Domain.Catalog;
using Microsoft.EntityFrameworkCore;

namespace MicroCommerce.ApiService.Features.Catalog.Storefront;

/// <summary>A Published Product's page: images, details, price and Availability.</summary>
public sealed class GetStorefrontProductEndpoint(CatalogDbContext db, TimeProvider timeProvider) : Endpoint<ProductIdRequest, ProductDetail>
{
    public override void Configure()
    {
        Get("/products/{id}");
        Group<StorefrontGroup>();
        Summary(s =>
        {
            s.Summary = "A Published Product";
            s.Responses[404] = "No such Product, or it isn't Published.";
        });
    }

    public override async Task HandleAsync(ProductIdRequest req, CancellationToken ct)
    {
        var id = ProductId.From(req.Id);
        var product = await db.Products.AsNoTracking().VisibleToBuyers().SingleOrDefaultAsync(p => p.Id == id, ct);
        if (product is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        var category = await db.Categories.AsNoTracking().SingleAsync(c => c.Id == product.CategoryId, ct);
        await Send.OkAsync(new ProductDetail(
            product.Id.Value,
            product.Name,
            product.Description,
            new CategoryRef(category.Id.Value, category.Name),
            product.Price.Value,
            Availability.Of(product.Stock, await db.ReservedAsync(product.Id, timeProvider.GetUtcNow(), ct)),
            product.Images.Select(i => new StorefrontImage(i.Id.Value, StorefrontUrls.Image(product.Id, i.Id))).ToList()), ct);
    }
}
