using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.Domain.Inventory;

/// <summary>
/// How many units of a Product are on hand. A Product that nobody counted yet has no StockItem, which is the same as
/// having none in stock. Every change bumps <see cref="Version"/>, so nobody saves over a change they didn't see (041 FR-007).
/// </summary>
public sealed class StockItem : AggregateRoot<ProductId>
{
    private StockItem()
    {
    }

    /// <summary>Units on hand, 0 or more. Buyers see Availability, never stock (041 FR-001).</summary>
    public int Stock { get; private set; }

    public int Version { get; private set; }

    public static StockItem Count(ProductId productId, int stock)
    {
        var item = new StockItem { Id = productId };
        item.Set(stock);
        return item;
    }

    /// <summary>An Admin counted the units.</summary>
    public void Set(int stock)
    {
        if (stock < 0) throw new DomainRuleViolation("Stock must be 0 or more");
        Stock = stock;
        Version++;
    }

    /// <summary>
    /// Sold units leave stock (041 FR-004). Never below 0: an Admin may have lowered the stock below what was reserved. It
    /// bumps the version, so an Admin who read the old stock can't save it back.
    /// </summary>
    public void Deduct(int quantity)
    {
        if (quantity <= 0) throw new DomainRuleViolation("The quantity sold must be above 0");
        Stock = Math.Max(0, Stock - quantity);
        Version++;
    }
}
