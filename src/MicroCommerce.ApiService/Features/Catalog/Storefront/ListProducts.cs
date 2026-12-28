using FastEndpoints;
using FluentValidation;
using MicroCommerce.Domain.Catalog;

namespace MicroCommerce.ApiService.Features.Catalog.Storefront;

public sealed record ListStorefrontProductsRequest(string? Query, Guid? CategoryId, int? Page, int? PageSize);

public sealed class ListStorefrontProductsValidator : Validator<ListStorefrontProductsRequest>
{
    public ListStorefrontProductsValidator()
    {
        RuleFor(x => x.Query).MaximumLength(200).WithMessage("query must be at most 200 characters.");
        RuleFor(x => x.Page).GreaterThanOrEqualTo(1).WithMessage("page must be 1 or more.");
        RuleFor(x => x.PageSize).GreaterThanOrEqualTo(1).WithMessage("pageSize must be 1 or more.");
    }
}

/// <summary>Published Products, searchable and by Category (038 FR-003, FR-004).</summary>
public sealed class ListStorefrontProductsEndpoint(IProductSearch search)
    : Endpoint<ListStorefrontProductsRequest, PagedResponse<ProductCard>>
{
    public override void Configure()
    {
        Get("/products");
        Group<StorefrontGroup>();
        Summary(s =>
        {
            s.Summary = "Browse and search Published Products";
            s.Responses[400] = "page or pageSize below 1, or query over 200 characters.";
        });
    }

    public override async Task HandleAsync(ListStorefrontProductsRequest req, CancellationToken ct)
    {
        var (page, pageSize) = Paging.Normalize(req.Page, req.PageSize);
        var (rows, total) = await search.SearchAsync(new ProductQuery(
            req.Query,
            req.CategoryId is { } c ? CategoryId.From(c) : null,
            page,
            pageSize), ct);

        var cards = rows
            .Select(r => new ProductCard(
                r.Id.Value, r.Name, r.CategoryId.Value, r.Price.Value, r.Available,
                r.CoverImageId is { } cover ? StorefrontUrls.Image(r.Id, cover) : null))
            .ToList();

        await Send.OkAsync(new PagedResponse<ProductCard>(cards, page, pageSize, total), ct);
    }
}
