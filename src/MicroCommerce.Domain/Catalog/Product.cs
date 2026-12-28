using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.Domain.Catalog;

/// <summary>
/// What the shop sells: name, description, one leaf Category, one price, its stock, and up to 9 ordered images. Every
/// change bumps <see cref="Version"/>, the optimistic concurrency token for the whole aggregate (038 FR-005). The leaf rule
/// needs other Categories, so the Catalog's handlers check it under a row lock.
/// </summary>
public sealed class Product : AggregateRoot<ProductId>
{
    public const int MaxNameLength = 200;
    public const int MaxDescriptionLength = 5000;
    public const int MaxImages = 9;

    private readonly List<ProductImage> _images = [];

    private Product()
    {
    }

    public string Name { get; private set; } = null!;

    public string? Description { get; private set; }

    public CategoryId CategoryId { get; private set; }

    public Money Price { get; private set; }

    /// <summary>Units on hand, 0 or more. Buyers see Availability, never stock (041 FR-001).</summary>
    public int Stock { get; private set; }

    public ProductStatus Status { get; private set; }

    /// <summary>In position order; the first is the cover.</summary>
    public IReadOnlyList<ProductImage> Images => _images.OrderBy(i => i.Position).ToList();

    public DateTimeOffset CreatedAt { get; private init; }

    public int Version { get; private set; }

    public static Product Create(
        ProductId id, string name, string? description, CategoryId categoryId, Money price, int stock, DateTimeOffset now)
    {
        var product = new Product { Id = id, Status = ProductStatus.Draft, CreatedAt = now, Version = 1 };
        product.SetDetails(name, description, categoryId, price, stock);
        return product;
    }

    /// <summary>Changes everything an Admin edits. The status stays.</summary>
    public void Edit(string name, string? description, CategoryId categoryId, Money price, int stock)
    {
        SetDetails(name, description, categoryId, price, stock);
        Version++;
    }

    /// <summary>
    /// Sold units leave stock (041 FR-004), whatever the Product's status now. Never below 0: an Admin may have lowered
    /// the stock below what was reserved. It bumps the version, so an Admin who read the old stock can't save it back.
    /// </summary>
    public void DeductStock(int quantity)
    {
        if (quantity <= 0) throw new DomainRuleViolation("The quantity sold must be above 0");
        Stock = Math.Max(0, Stock - quantity);
        Version++;
    }

    /// <summary>Appends an image; the first image is the cover.</summary>
    public void AddImage(ProductImageId id, ImageFormat format, long sizeBytes, DateTimeOffset now)
    {
        if (_images.Count >= MaxImages) throw new ImageLimitReachedException();
        if (sizeBytes is <= 0 or > ProductImage.MaxSizeBytes)
            throw new DomainRuleViolation($"An image must be at most {ProductImage.MaxSizeBytes} bytes");

        _images.Add(ProductImage.Create(id, _images.Count, format, sizeBytes, now));
        Version++;
    }

    /// <summary>Puts the images in the given order, which must name each current image exactly once.</summary>
    public void ReorderImages(IReadOnlyList<ProductImageId> order)
    {
        if (order.Count != _images.Count || order.Distinct().Count() != order.Count || order.Any(id => _images.All(i => i.Id != id)))
            throw new DomainRuleViolation("The new order must list each of the Product's images exactly once");

        foreach (var (position, id) in order.Index()) _images.Single(i => i.Id == id).Position = position;
        Version++;
    }

    public void RemoveImage(ProductImageId id)
    {
        var image = _images.SingleOrDefault(i => i.Id == id) ?? throw new DomainRuleViolation("The Product has no such image");
        _images.Remove(image);
        foreach (var (position, remaining) in _images.OrderBy(i => i.Position).Index()) remaining.Position = position;
        Version++;
    }

    public bool HasImage(ProductImageId id) => _images.Any(i => i.Id == id);

    public void Publish() => MoveTo(ProductStatus.Published);

    public void Unpublish() => MoveTo(ProductStatus.Draft);

    private void MoveTo(ProductStatus status)
    {
        if (Status == status) return;
        Status = status;
        Version++;
    }

    private void SetDetails(string name, string? description, CategoryId categoryId, Money price, int stock)
    {
        var trimmedName = name?.Trim() ?? string.Empty;
        if (trimmedName.Length is 0 or > MaxNameLength)
            throw new DomainRuleViolation($"A Product name must be 1 to {MaxNameLength} characters");

        var trimmedDescription = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (trimmedDescription?.Length > MaxDescriptionLength)
            throw new DomainRuleViolation($"A Product description must be at most {MaxDescriptionLength} characters");
        if (stock < 0) throw new DomainRuleViolation("Stock must be 0 or more");

        Name = trimmedName;
        Description = trimmedDescription;
        CategoryId = categoryId;
        Price = price;
        Stock = stock;
    }
}

/// <summary>A Product already has the most images it may have (038 FR-001).</summary>
public sealed class ImageLimitReachedException() : DomainRuleViolation($"A Product can have at most {Product.MaxImages} images");
