using MicroCommerce.ServiceDefaults;

namespace MicroCommerce.Carts.Domain;

/// <summary>
/// An Account's working list of Products it may buy; one per Account, so the Account's ID is its key.
/// It holds no stock and no price. Every change bumps <see cref="Version"/>, the concurrency token.
/// </summary>
public sealed class Cart
{
    public const int MaxQuantity = 99;
    public const int MaxLines = 50;

    private readonly List<CartLine> _lines = [];

    private Cart()
    {
    }

    public AccountId Id { get; private init; }

    public int Version { get; private set; }

    /// <summary>In the order they were first added.</summary>
    public IReadOnlyList<CartLine> Lines => _lines.OrderBy(l => l.Position).ToList();

    public static Cart For(AccountId accountId) => new() { Id = accountId };

    /// <summary>Adds a Product, or adds to its quantity when the Cart already has it.</summary>
    public void Add(ProductId productId, int quantity)
    {
        if (Find(productId) is { } line)
        {
            line.Quantity = Checked(line.Quantity + quantity);
        }
        else
        {
            if (_lines.Count >= MaxLines) throw new DomainRuleViolationException($"A Cart can hold at most {MaxLines} different Products");
            var position = _lines.Count == 0 ? 0 : _lines.Max(l => l.Position) + 1;
            _lines.Add(new CartLine(productId, Checked(quantity), position));
        }

        Version++;
    }

    /// <summary>Returns false when the Cart doesn't have the Product.</summary>
    public bool SetQuantity(ProductId productId, int quantity)
    {
        if (Find(productId) is not { } line) return false;
        line.Quantity = Checked(quantity);
        Version++;
        return true;
    }

    /// <summary>Returns false when the Cart doesn't have the Product.</summary>
    public bool Remove(ProductId productId)
    {
        if (Find(productId) is not { } line) return false;
        _lines.Remove(line);
        Version++;
        return true;
    }

    /// <summary>An Order bought these. What the Buyer added since then stays (040 FR-005).</summary>
    public void RemovePurchase(IEnumerable<(ProductId ProductId, int Quantity)> bought)
    {
        foreach (var (productId, quantity) in bought)
        {
            if (Find(productId) is not { } line) continue;
            if (line.Quantity > quantity) line.Quantity -= quantity;
            else _lines.Remove(line);
        }

        Version++;
    }

    private CartLine? Find(ProductId productId) => _lines.Find(l => l.ProductId == productId);

    private static int Checked(int quantity) =>
        quantity is >= 1 and <= MaxQuantity
            ? quantity
            : throw new DomainRuleViolationException($"A Cart line's quantity must be 1 to {MaxQuantity}");
}

/// <summary>One Product in a Cart with the quantity wanted.</summary>
public sealed class CartLine
{
    internal CartLine(ProductId productId, int quantity, int position)
    {
        ProductId = productId;
        Quantity = quantity;
        Position = position;
    }

    public ProductId ProductId { get; private init; }

    public int Quantity { get; internal set; }

    public int Position { get; private init; }
}
