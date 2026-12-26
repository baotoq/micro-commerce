using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.Domain.Traffic;

/// <summary>
/// One opening of a Published Product's page. It never says who opened it (FR-008).
/// </summary>
public sealed class ProductView : AggregateRoot<ProductViewId>
{
    private ProductView() { }

    public MerchantId MerchantId { get; private init; }

    public ProductId ProductId { get; private init; }

    public DateTimeOffset ViewedAt { get; private init; }

    /// <summary>The search whose results the Product was opened from, if any (FR-004).</summary>
    public SearchKeyword? SearchKeyword { get; private init; }

    /// <summary>
    /// The view to count, or null when the visitor owns the Product's Merchant: a Merchant checking its
    /// own Product isn't traffic (FR-001).
    /// </summary>
    public static ProductView? Record(
        ProductId productId, MerchantId merchantId, MerchantId? visitorsMerchantId, SearchKeyword? searchKeyword, DateTimeOffset now) =>
        visitorsMerchantId == merchantId
            ? null
            : new ProductView
            {
                Id = ProductViewId.New(),
                MerchantId = merchantId,
                ProductId = productId,
                ViewedAt = now,
                SearchKeyword = searchKeyword,
            };
}
