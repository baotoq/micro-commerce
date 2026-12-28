using FastEndpoints;
using FluentValidation;
using MicroCommerce.ApiService.Features.Accounts;
using MicroCommerce.ApiService.Features.Catalog.AdminProducts;
using MicroCommerce.ApiService.Infrastructure;
using MicroCommerce.Domain.Catalog;

namespace MicroCommerce.ApiService.Features.Catalog.ProductImages;

public sealed record AddImageRequest(Guid Id, Guid ImageId);

public sealed class AddImageValidator : Validator<AddImageRequest>
{
    public AddImageValidator() => RuleFor(x => x.ImageId).NotEmpty().WithMessage("imageId is required.");
}

/// <summary>
/// An Admin adds an image to a Product. The file is already in Media, which gave out its ID (039); the Catalog keeps only
/// that ID. Adding the same image again changes nothing, so a request can be repeated.
/// </summary>
public sealed class AddImageEndpoint(AdminCatalog catalog) : Endpoint<AddImageRequest, AdminProductResponse>
{
    public override void Configure()
    {
        Post("/products/{id}/images");
        Group<AdminGroup>();
        Summary(s =>
        {
            s.Summary = "Add an uploaded image to a Product";
            s.Responses[200] = "The image is the Product's last one.";
            s.Responses[400] = "imageId is missing.";
            s.Responses[404] = "No such Product.";
            s.Responses[409] = "image-limit-reached or product-version-conflict (a concurrent change; retry).";
        });
    }

    public override async Task HandleAsync(AddImageRequest req, CancellationToken ct) =>
        await (await catalog.LoadForChangeAsync(req.Id, version: null, ct) switch
        {
            Product product => AddAsync(product, ProductImageId.From(req.ImageId), ct),
            RefusedChange refused => Send.ResultAsync(refused.Response),
        });

    private async Task AddAsync(Product product, ProductImageId imageId, CancellationToken ct)
    {
        if (!product.HasImage(imageId))
        {
            if (product.Images.Count >= Product.MaxImages)
            {
                await Send.ResultAsync(Problems.Conflict(Problems.ImageLimitReached));
                return;
            }

            product.AddImage(imageId);
            if (!await ProductEndpointSupport.TrySaveAsync(HttpContext, catalog.Db, ct)) return;
        }

        await Send.OkAsync(await catalog.ToResponseAsync(product, ct), ct);
    }
}
