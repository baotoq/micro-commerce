using FastEndpoints;
using MicroCommerce.ApiService.Features.Accounts;
using MicroCommerce.Domain.Catalog;

namespace MicroCommerce.ApiService.Features.Catalog.AdminProducts;

/// <summary>An Admin edits a Product; the status stays.</summary>
public sealed class UpdateProductEndpoint(AdminCatalog catalog) : Endpoint<UpdateProductRequest, AdminProductResponse>
{
    public override void Configure()
    {
        Put("/products/{id}");
        Group<AdminGroup>();
        Summary(s =>
        {
            s.Summary = "Edit a Product";
            s.Responses[400] = "A field is invalid, or categoryId isn't an existing leaf Category.";
            s.Responses[401] = "Not signed in.";
            s.Responses[403] = "Not an Admin.";
            s.Responses[404] = "No such Product.";
            s.Responses[409] = "product-version-conflict: stale version.";
        });
    }

    public override async Task HandleAsync(UpdateProductRequest req, CancellationToken ct) =>
        await (await catalog.LoadForChangeAsync(req.Id, req.Version, ct) switch
        {
            Product product => EditAsync(product, req, ct),
            RefusedChange refused => Send.ResultAsync(refused.Response),
        });

    private async Task EditAsync(Product product, UpdateProductRequest req, CancellationToken ct)
    {
        var categoryId = CategoryId.From(req.CategoryId);
        var moving = product.CategoryId != categoryId;
        product.Edit(req.Name, req.Description, categoryId, Money.From(req.Price!.Value), req.Stock!.Value);

        if (moving)
        {
            try
            {
                if (!await ProductEndpointSupport.SaveInLeafAsync(catalog.Db, categoryId, () => { }, ct))
                {
                    AddError(r => r.CategoryId, ProductEndpointSupport.NotALeaf);
                    await Send.ErrorsAsync(cancellation: ct);
                    return;
                }
            }
            catch (Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException)
            {
                await Send.ResultAsync(Infrastructure.Problems.Conflict(Infrastructure.Problems.ProductVersionConflict));
                return;
            }
        }
        else if (!await ProductEndpointSupport.TrySaveAsync(HttpContext, catalog.Db, ct))
        {
            return;
        }

        await Send.OkAsync(await catalog.ToResponseAsync(product, ct), ct);
    }
}
