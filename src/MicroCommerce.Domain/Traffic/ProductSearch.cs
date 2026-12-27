using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.Domain.Traffic;

/// <summary>One search submitted in the Marketplace. It never says who searched (FR-008).</summary>
public sealed class ProductSearch : AggregateRoot<ProductSearchId>
{
    private ProductSearch() { }

    public SearchKeyword Keyword { get; private init; }

    public DateTimeOffset SearchedAt { get; private init; }

    public static ProductSearch Record(SearchKeyword keyword, DateTimeOffset now) =>
        new() { Id = ProductSearchId.New(), Keyword = keyword, SearchedAt = now };
}
