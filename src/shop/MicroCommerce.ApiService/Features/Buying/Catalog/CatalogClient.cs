using Grpc.Core;
using MicroCommerce.Contracts.Catalog.V1;
using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.ApiService.Features.Buying.Catalog;

/// <summary>A Product that Buyers can see now, with what a Cart line needs.</summary>
public sealed record CatalogProduct(ProductId Id, string Name, Money Price, ProductImageId? CoverImageId);

/// <summary>What a Cart needs of Catalog (038).</summary>
public interface ICatalogClient
{
    /// <summary>The Products by ID. One that Buyers can't see, or that doesn't exist, is absent.</summary>
    /// <exception cref="CatalogUnavailableException">Catalog didn't answer in time.</exception>
    Task<IReadOnlyDictionary<ProductId, CatalogProduct>> GetProductsAsync(IReadOnlyCollection<ProductId> productIds, CancellationToken ct);
}

/// <summary>Catalog can't be reached now. A Cart without prices can't be shown, so the request ends with a 503.</summary>
public sealed class CatalogUnavailableException(Exception innerException) : Exception("Catalog can't be reached.", innerException);

public sealed class GrpcCatalogClient(CatalogService.CatalogServiceClient catalog, TimeProvider timeProvider) : ICatalogClient
{
    // A Buyer waits for this. It takes a few milliseconds when all is well.
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    public async Task<IReadOnlyDictionary<ProductId, CatalogProduct>> GetProductsAsync(IReadOnlyCollection<ProductId> productIds, CancellationToken ct)
    {
        if (productIds.Count == 0) return new Dictionary<ProductId, CatalogProduct>();

        var request = new GetProductsRequest();
        request.ProductIds.AddRange(productIds.Select(id => id.Value.ToString()));
        try
        {
            var response = await catalog.GetProductsAsync(request, deadline: timeProvider.GetUtcNow().UtcDateTime + Timeout, cancellationToken: ct);
            return response.Products.Select(FromContract).ToDictionary(p => p.Id);
        }
        catch (RpcException e) when (e.StatusCode is StatusCode.Unavailable or StatusCode.DeadlineExceeded)
        {
            throw new CatalogUnavailableException(e);
        }
    }

    private static CatalogProduct FromContract(Product product) => new(
        ProductId.From(Guid.Parse(product.Id)),
        product.Name,
        Money.From(product.Price),
        product.HasCoverImageId ? ProductImageId.From(Guid.Parse(product.CoverImageId)) : null);
}
