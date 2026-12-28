using FastEndpoints;
using FluentValidation;
using MicroCommerce.ApiService.Features.Accounts;
using Microsoft.EntityFrameworkCore;

namespace MicroCommerce.ApiService.Features.Catalog.AdminProducts;

public sealed record ListAdminProductsRequest(int? Page, int? PageSize);

public sealed class ListAdminProductsValidator : Validator<ListAdminProductsRequest>
{
    public ListAdminProductsValidator()
    {
        RuleFor(x => x.Page).GreaterThanOrEqualTo(1).WithMessage("page must be 1 or more.");
        RuleFor(x => x.PageSize).GreaterThanOrEqualTo(1).WithMessage("pageSize must be 1 or more.");
    }
}

/// <summary>Every Product, newest first, with its price and stock.</summary>
public sealed class ListAdminProductsEndpoint(AdminCatalog catalog)
    : Endpoint<ListAdminProductsRequest, PagedResponse<AdminProductSummary>>
{
    public override void Configure()
    {
        Get("/products");
        Group<AdminGroup>();
        Summary(s =>
        {
            s.Summary = "Every Product, in every status";
            s.Responses[401] = "Not signed in.";
            s.Responses[403] = "Not an Admin.";
        });
    }

    public override async Task HandleAsync(ListAdminProductsRequest req, CancellationToken ct)
    {
        var (page, pageSize) = Paging.Normalize(req.Page, req.PageSize);
        var query = catalog.Db.Products.AsNoTracking();
        var total = await query.CountAsync(ct);

        var rows = await query
            .OrderByDescending(p => p.CreatedAt).ThenByDescending(p => p.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(p => new
            {
                p.Id,
                p.Name,
                p.CategoryId,
                p.Status,
                p.Price,
                p.Stock,
                Cover = p.Images.Where(i => i.Position == 0).Select(i => (Domain.Catalog.ProductImageId?)i.Id).FirstOrDefault(),
                p.CreatedAt,
            })
            .ToListAsync(ct);

        var items = rows.Select(r => new AdminProductSummary(
            r.Id.Value, r.Name, r.CategoryId.Value, r.Status.ToString(), r.Price.Value, r.Stock,
            r.Cover is { } cover ? AdminProductResponse.ImageUrl(r.Id, cover) : null,
            r.CreatedAt)).ToList();

        await Send.OkAsync(new PagedResponse<AdminProductSummary>(items, page, pageSize, total), ct);
    }
}
