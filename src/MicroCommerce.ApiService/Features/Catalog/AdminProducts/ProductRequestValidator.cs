using FastEndpoints;
using FluentValidation;
using MicroCommerce.Domain.Catalog;

namespace MicroCommerce.ApiService.Features.Catalog.AdminProducts;

/// <summary>What an Admin sends to create or edit a Product.</summary>
public interface IProductRequest
{
    string Name { get; }

    string? Description { get; }

    Guid CategoryId { get; }

    long? Price { get; }

    int? Stock { get; }
}

public sealed record CreateProductRequest(string Name, string? Description, Guid CategoryId, long? Price, int? Stock) : IProductRequest;

public sealed record UpdateProductRequest(
    Guid Id, string Name, string? Description, Guid CategoryId, long? Price, int? Stock, int? Version) : IProductRequest;

public sealed class CreateProductValidator : Validator<CreateProductRequest>
{
    public CreateProductValidator() => ProductRequestRules.Add(this);
}

public sealed class UpdateProductValidator : Validator<UpdateProductRequest>
{
    public UpdateProductValidator()
    {
        ProductRequestRules.Add(this);
        RuleFor(x => x.Version).NotNull().GreaterThan(0).WithMessage("version is required.");
    }
}

/// <summary>The Product validation rules, each reported on its own field.</summary>
internal static class ProductRequestRules
{
    public static void Add<T>(AbstractValidator<T> v) where T : IProductRequest
    {
        v.RuleFor(x => x.Name).Must(n => n?.Trim().Length is > 0 and <= Product.MaxNameLength)
            .WithMessage($"name must be 1 to {Product.MaxNameLength} characters.");
        v.RuleFor(x => x.Description).MaximumLength(Product.MaxDescriptionLength)
            .WithMessage($"description must be at most {Product.MaxDescriptionLength} characters.");
        v.RuleFor(x => x.CategoryId).NotEmpty().WithMessage("categoryId is required.");
        v.RuleFor(x => x.Price).Must(p => p is > 0 and <= Money.MaxValue)
            .WithMessage($"price must be above 0 and at most {Money.MaxValue}.");
        v.RuleFor(x => x.Stock).Must(s => s >= 0).WithMessage("stock must be 0 or more.");
    }
}
