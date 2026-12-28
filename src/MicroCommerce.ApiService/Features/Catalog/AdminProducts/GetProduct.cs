using FastEndpoints;
using MicroCommerce.ApiService.Features.Accounts;
using MicroCommerce.Domain.Catalog;
using Microsoft.EntityFrameworkCore;

namespace MicroCommerce.ApiService.Features.Catalog.AdminProducts;

public sealed record ProductIdRequest(Guid Id);

/// <summary>A Product, in any status.</summary>
public sealed class GetAdminProductEndpoint(AdminCatalog catalog) : Endpoint<ProductIdRequest, AdminProductResponse>
{
    public override void Configure()
    {
        Get("/products/{id}");
        Group<AdminGroup>();
        Summary(s =>
        {
            s.Summary = "A Product, in any status";
            s.Responses[401] = "Not signed in.";
            s.Responses[403] = "Not an Admin.";
            s.Responses[404] = "No such Product.";
        });
    }

    public override async Task HandleAsync(ProductIdRequest req, CancellationToken ct)
    {
        var id = ProductId.From(req.Id);
        var product = await catalog.Db.Products.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, ct);
        if (product is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        await Send.OkAsync(await catalog.ToResponseAsync(product, ct), ct);
    }
}
