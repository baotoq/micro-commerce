using System.Collections.Concurrent;
using MicroCommerce.ApiService.Features.Buying.Catalog;
using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.FunctionalTests;

/// <summary>Stands in for Catalog, and holds only what Buyers can see. Catalog's own tests check what that is.</summary>
public sealed class FakeCatalog : ICatalogClient
{
    private readonly ConcurrentDictionary<ProductId, CatalogProduct> _published = new();
    private readonly ConcurrentDictionary<ProductId, bool> _unanswered = new();

    /// <summary>Buyers see the Product from now on, or see its new name and price.</summary>
    public void Publish(Guid id, string name, long price, Guid? coverImageId = null) =>
        _published[ProductId.From(id)] = new CatalogProduct(
            ProductId.From(id), name, Money.From(price), coverImageId is { } cover ? ProductImageId.From(cover) : null);

    public void Unpublish(Guid id) => _published.TryRemove(ProductId.From(id), out _);

    /// <summary>Asking for this Product goes as if Catalog were away. Other tests run at the same time, so it can't be away for all.</summary>
    public void GoAwayFor(Guid id) => _unanswered[ProductId.From(id)] = true;

    public void ComeBackFor(Guid id) => _unanswered.TryRemove(ProductId.From(id), out _);

    public Task<IReadOnlyDictionary<ProductId, CatalogProduct>> GetProductsAsync(IReadOnlyCollection<ProductId> productIds, CancellationToken ct)
    {
        if (productIds.Any(_unanswered.ContainsKey)) throw new CatalogUnavailableException(new TimeoutException());
        return Task.FromResult<IReadOnlyDictionary<ProductId, CatalogProduct>>(
            productIds.Where(_published.ContainsKey).ToDictionary(id => id, id => _published[id]));
    }
}
