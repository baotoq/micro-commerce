using FastEndpoints;
using FluentValidation;
using MicroCommerce.ApiService.Features.Accounts;
using MicroCommerce.ApiService.Features.Inventory.Data;
using MicroCommerce.ApiService.Infrastructure;
using MicroCommerce.ApiService.Infrastructure.Data;
using MicroCommerce.Domain.Inventory;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace MicroCommerce.ApiService.Features.Inventory;

public sealed record ProductsRequest([property: QueryParam] Guid[] ProductIds);

public sealed class ProductsValidator : Validator<ProductsRequest>
{
    /// <summary>A page of Products, whichever list it comes from.</summary>
    public const int MaxProducts = 100;

    public ProductsValidator() =>
        RuleFor(x => x.ProductIds).Must(ids => ids is { Length: > 0 and <= MaxProducts })
            .WithMessage($"productIds must name 1 to {MaxProducts} Products.");
}

/// <summary>How many units of a Product can still be bought.</summary>
public sealed record AvailabilityResponse(Guid ProductId, int Availability);

/// <summary>Public, like the Products themselves (Principle IV: explicitly public).</summary>
public sealed class GetAvailabilityEndpoint(IStockLevels levels) : Endpoint<ProductsRequest, IReadOnlyList<AvailabilityResponse>>
{
    public override void Configure()
    {
        Get("/availability");
        AllowAnonymous();
        Summary(s =>
        {
            s.Summary = "How many units of each Product can still be bought";
            s.Description = "Repeat productIds for each Product. One that nobody counted yet has 0.";
            s.Responses[400] = "No Product, or too many.";
        });
    }

    public override async Task HandleAsync(ProductsRequest req, CancellationToken ct)
    {
        var found = await levels.GetAsync(req.ProductIds.Select(ProductId.From).ToList(), ct);
        await Send.OkAsync(found.Values.Select(l => new AvailabilityResponse(l.ProductId.Value, l.Availability)).ToList(), ct);
    }
}

/// <summary>A Product's stock as an Admin sees it. Send the version back with a change; 0 means that nobody counted it yet.</summary>
public sealed record StockResponse(Guid ProductId, int Stock, int Reserved, int Version)
{
    public static StockResponse From(StockLevel level) => new(level.ProductId.Value, level.Stock, level.Reserved, level.Version);
}

public sealed class GetStockEndpoint(IStockLevels levels) : Endpoint<ProductsRequest, IReadOnlyList<StockResponse>>
{
    public override void Configure()
    {
        Get("/stock");
        Group<AdminGroup>();
        Summary(s =>
        {
            s.Summary = "What is on hand of each Product, and what Orders hold of it";
            s.Responses[400] = "No Product, or too many.";
            s.Responses[401] = "Not signed in.";
            s.Responses[403] = "Not an Admin.";
        });
    }

    public override async Task HandleAsync(ProductsRequest req, CancellationToken ct)
    {
        var found = await levels.GetAsync(req.ProductIds.Select(ProductId.From).ToList(), ct);
        await Send.OkAsync(found.Values.Select(StockResponse.From).ToList(), ct);
    }
}

public sealed record SetStockRequest(Guid ProductId, int? Stock, int? Version);

public sealed class SetStockValidator : Validator<SetStockRequest>
{
    public SetStockValidator()
    {
        RuleFor(x => x.Stock).NotNull().GreaterThanOrEqualTo(0).WithMessage("stock must be 0 or more.");
        RuleFor(x => x.Version).NotNull().GreaterThanOrEqualTo(0).WithMessage("version is required.");
    }
}

/// <summary>An Admin says how many units are on hand. Inventory doesn't ask Catalog whether the Product exists.</summary>
public sealed class SetStockEndpoint(InventoryDbContext db, IStockLevels levels) : Endpoint<SetStockRequest, StockResponse>
{
    public override void Configure()
    {
        Put("/stock/{productId}");
        Group<AdminGroup>();
        Summary(s =>
        {
            s.Summary = "Set how many units of a Product are on hand";
            s.Responses[400] = "stock or version is missing or below 0.";
            s.Responses[401] = "Not signed in.";
            s.Responses[403] = "Not an Admin.";
            s.Responses[409] = "stock-version-conflict: the stock changed since it was read, by a sale for example.";
        });
    }

    public override async Task HandleAsync(SetStockRequest req, CancellationToken ct)
    {
        var productId = ProductId.From(req.ProductId);
        var item = await db.StockItems.SingleOrDefaultAsync(s => s.Id == productId, ct);
        if ((item?.Version ?? 0) != req.Version)
        {
            await Send.ResultAsync(Problems.Conflict(Problems.StockVersionConflict));
            return;
        }

        if (item is null) db.StockItems.Add(StockItem.Count(productId, req.Stock!.Value));
        else item.Set(req.Stock!.Value);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e is DbUpdateConcurrencyException || e.IsUniqueViolation())
        {
            await Send.ResultAsync(Problems.Conflict(Problems.StockVersionConflict));
            return;
        }

        await Send.OkAsync(StockResponse.From((await levels.GetAsync([productId], ct))[productId]), ct);
    }
}
