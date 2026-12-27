using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.Domain.Buying;

/// <summary>
/// An Account's working list of Variants it may buy; one per Account, so the Account's ID is its key.
/// It holds no stock and no price. Every change bumps <see cref="Version"/>, the concurrency token.
/// </summary>
public sealed class Cart : AggregateRoot<AccountId>
{
    public const int MaxQuantity = 99;
    public const int MaxLines = 50;

    private readonly List<CartLine> _lines = [];

    private Cart()
    {
    }

    public int Version { get; private set; }

    /// <summary>In the order they were first added.</summary>
    public IReadOnlyList<CartLine> Lines => _lines.OrderBy(l => l.Position).ToList();

    public static Cart For(AccountId accountId) => new() { Id = accountId };

    /// <summary>Adds a Variant, or adds to its quantity when the Cart already has it.</summary>
    public void Add(VariantId variantId, int quantity)
    {
        if (Find(variantId) is { } line)
        {
            line.Quantity = Checked(line.Quantity + quantity);
        }
        else
        {
            if (_lines.Count >= MaxLines) throw new DomainRuleViolation($"A Cart can hold at most {MaxLines} different Variants");
            var position = _lines.Count == 0 ? 0 : _lines.Max(l => l.Position) + 1;
            _lines.Add(new CartLine(variantId, Checked(quantity), position));
        }

        Version++;
    }

    /// <summary>Returns false when the Cart doesn't have the Variant.</summary>
    public bool SetQuantity(VariantId variantId, int quantity)
    {
        if (Find(variantId) is not { } line) return false;
        line.Quantity = Checked(quantity);
        Version++;
        return true;
    }

    /// <summary>Returns false when the Cart doesn't have the Variant.</summary>
    public bool Remove(VariantId variantId)
    {
        if (Find(variantId) is not { } line) return false;
        _lines.Remove(line);
        Version++;
        return true;
    }

    /// <summary>A placed Checkout empties the Cart.</summary>
    public void Empty()
    {
        _lines.Clear();
        Version++;
    }

    private CartLine? Find(VariantId variantId) => _lines.Find(l => l.VariantId == variantId);

    private static int Checked(int quantity) =>
        quantity is >= 1 and <= MaxQuantity
            ? quantity
            : throw new DomainRuleViolation($"A Cart line's quantity must be 1 to {MaxQuantity}");
}

/// <summary>One Variant in a Cart with the quantity wanted.</summary>
public sealed class CartLine
{
    internal CartLine(VariantId variantId, int quantity, int position)
    {
        VariantId = variantId;
        Quantity = quantity;
        Position = position;
    }

    public VariantId VariantId { get; private init; }

    public int Quantity { get; internal set; }

    public int Position { get; private init; }
}
