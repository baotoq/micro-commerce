using System.Text.Json.Serialization;
using MicroCommerce.ApiService.Features.Buying.Data;
using MicroCommerce.ApiService.Features.Catalog;
using MicroCommerce.ApiService.Infrastructure;
using MicroCommerce.ApiService.Infrastructure.Data;
using MicroCommerce.Domain.Buying;
using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace MicroCommerce.ApiService.Features.Buying;

/// <summary>Why a Cart line can't be bought as it is.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CartLineReason>))]
public enum CartLineReason
{
    /// <summary>Buyers can't see the Product now, or it no longer exists.</summary>
    Unavailable,

    /// <summary>The quantity is above Availability.</summary>
    NotEnoughAvailable,

    /// <summary>It would take the total past the largest amount the shop handles.</summary>
    TotalTooLarge,
}

/// <summary>
/// One Cart line, read live. The name and price are null when it is Unavailable. Availability
/// is there only when the line asks for more than it.
/// </summary>
public sealed record CartLineResponse(
    Guid ProductId,
    int Quantity,
    string? ProductName,
    long? UnitPrice,
    long? LineTotal,
    Guid? CoverImageId,
    int? Availability,
    CartLineReason? Reason);

/// <summary>Totals count only the lines that can be bought, those without a reason. Without any, there is no Shipping Fee.</summary>
public sealed record CartResponse(IReadOnlyList<CartLineResponse> Lines, long ItemsTotal, long ShippingFee, long Total);

/// <summary>A Cart as shown, and the offers it was read from.</summary>
public sealed record CartView(CartResponse Response, IReadOnlyDictionary<ProductId, ProductOffer> Offers);

/// <summary>Loads, saves and shows a Cart. Prices and Availability are always read live from Catalog.</summary>
public sealed class BuyerCart(BuyingDbContext db, ICatalogLookup catalog, IOptions<BuyingOptions> options)
{
    /// <summary>The Account's Cart, tracked; a new empty one when it has none yet.</summary>
    public async Task<Cart> LoadAsync(AccountId accountId, CancellationToken ct)
    {
        var cart = await db.Carts.SingleOrDefaultAsync(c => c.Id == accountId, ct);
        if (cart is not null) return cart;

        cart = Cart.For(accountId);
        db.Carts.Add(cart);
        return cart;
    }

    /// <summary>Saves an edit and returns the Cart as it now is, or 409 cart-conflict when a concurrent edit won.</summary>
    public async Task<IResult> SaveAndShowAsync(Cart cart, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e is DbUpdateConcurrencyException || e.IsUniqueViolation())
        {
            // Another request changed the Cart, or created it first.
            return Problems.Conflict(Problems.CartConflict);
        }

        return TypedResults.Ok((await ViewAsync(cart, ct)).Response);
    }

    public async Task<CartView> ViewAsync(Cart cart, CancellationToken ct)
    {
        var offers = await catalog.GetOffersAsync(cart.Lines.Select(l => l.ProductId).ToList(), ct);

        var shippingFee = options.Value.ShippingFee;
        long itemsTotal = 0;
        var lines = new List<CartLineResponse>();
        foreach (var line in cart.Lines)
        {
            if (!offers.TryGetValue(line.ProductId, out var offer))
            {
                lines.Add(new CartLineResponse(line.ProductId.Value, line.Quantity, null, null, null, null, null, CartLineReason.Unavailable));
                continue;
            }

            // At most 99 × Money.MaxValue, which a long holds.
            var lineTotal = offer.UnitPrice.Value * line.Quantity;
            CartLineReason? reason = null;
            if (line.Quantity > offer.Availability) reason = CartLineReason.NotEnoughAvailable;
            else if (lineTotal > Money.MaxValue - itemsTotal - shippingFee) reason = CartLineReason.TotalTooLarge;
            if (reason is null) itemsTotal += lineTotal;

            lines.Add(new CartLineResponse(
                line.ProductId.Value, line.Quantity, offer.ProductName, offer.UnitPrice.Value,
                reason == CartLineReason.TotalTooLarge ? null : lineTotal, offer.CoverImageId?.Value,
                reason == CartLineReason.NotEnoughAvailable ? offer.Availability : null, reason));
        }

        var fee = itemsTotal > 0 ? shippingFee : 0;
        return new CartView(new CartResponse(lines, itemsTotal, fee, itemsTotal + fee), offers);
    }
}
