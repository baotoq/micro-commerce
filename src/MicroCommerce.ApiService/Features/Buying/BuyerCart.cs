using System.Text.Json.Serialization;
using MicroCommerce.ApiService.Features.Accounts;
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

/// <summary>Why a Cart line can't be bought as it is (006 FR-008).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CartLineReason>))]
public enum CartLineReason
{
    /// <summary>Buyers can't see the Variant now, or it no longer exists.</summary>
    Unavailable,

    /// <summary>The quantity is above Availability.</summary>
    NotEnoughAvailable,

    /// <summary>The quantity is above what the Account can still buy at the Flash Sale price.</summary>
    FlashSaleLimit,

    /// <summary>It belongs to the Account's own Merchant.</summary>
    OwnMerchant,

    /// <summary>It would take the total past the largest amount the Marketplace handles.</summary>
    TotalTooLarge,
}

/// <summary>
/// One Cart line, read live. The Product, Shop and price are null when it is Unavailable. Availability
/// is there only when the line asks for more than it (006 FR-013).
/// </summary>
public sealed record CartLineResponse(
    Guid VariantId,
    int Quantity,
    Guid? ProductId,
    string? ProductName,
    IReadOnlyList<string> OptionValues,
    Guid? ShopId,
    string? ShopName,
    long? UnitPrice,
    long? LineTotal,
    string? CoverImageUrl,
    int? Availability,
    CartLineReason? Reason);

/// <summary>Totals count only the lines that can be bought, those without a reason.</summary>
public sealed record CartResponse(IReadOnlyList<CartLineResponse> Lines, long ItemsTotal, long ShippingTotal, long Total);

/// <summary>A Cart as shown, and the offers it was read from.</summary>
public sealed record CartView(CartResponse Response, IReadOnlyDictionary<VariantId, VariantOffer> Offers)
{
    /// <summary>What the lines that can be bought add up to, by Merchant.</summary>
    public IReadOnlyDictionary<MerchantId, long> Subtotals => Response.Lines.Where(l => l.Reason is null)
        .GroupBy(l => Offers[VariantId.From(l.VariantId)].MerchantId)
        .ToDictionary(g => g.Key, g => g.Sum(l => l.LineTotal!.Value));
}

/// <summary>Loads, saves and shows a Cart. Prices and Availability are always read live from Catalog.</summary>
public sealed class BuyerCart(BuyingDbContext db, ICatalogLookup catalog, IMerchantDirectory merchants, IOptions<BuyingOptions> options)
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
        var offers = await catalog.GetOffersAsync(cart.Lines.Select(l => l.VariantId).ToList(), cart.Id, ct);
        var own = await merchants.FindByAccountAsync(cart.Id, ct);

        var shippingFee = options.Value.ShippingFee;
        var charged = new HashSet<MerchantId>();
        long itemsTotal = 0, shippingTotal = 0;
        var lines = new List<CartLineResponse>();
        foreach (var line in cart.Lines)
        {
            if (!offers.TryGetValue(line.VariantId, out var offer))
            {
                lines.Add(new CartLineResponse(
                    line.VariantId.Value, line.Quantity, null, null, [], null, null, null, null, null, null, CartLineReason.Unavailable));
                continue;
            }

            // At most 99 × Money.MaxValue, which a long holds.
            var lineTotal = offer.UnitPrice.Value * line.Quantity;
            var fee = charged.Contains(offer.MerchantId) ? 0 : shippingFee;
            CartLineReason? reason =
                own?.Id == offer.MerchantId ? CartLineReason.OwnMerchant
                : line.Quantity > offer.Availability ? CartLineReason.NotEnoughAvailable
                : line.Quantity > offer.FlashSale?.CanBuy ? CartLineReason.FlashSaleLimit
                : lineTotal > Money.MaxValue - itemsTotal - shippingTotal - fee ? CartLineReason.TotalTooLarge
                : null;
            if (reason is null)
            {
                itemsTotal += lineTotal;
                shippingTotal += fee;
                charged.Add(offer.MerchantId);
            }

            lines.Add(new CartLineResponse(
                line.VariantId.Value, line.Quantity, offer.ProductId.Value, offer.ProductName, offer.OptionValues,
                offer.MerchantId.Value, offer.ShopName, offer.UnitPrice.Value,
                reason == CartLineReason.TotalTooLarge ? null : lineTotal, offer.CoverImageUrl,
                reason switch
                {
                    CartLineReason.NotEnoughAvailable => offer.Availability,
                    CartLineReason.FlashSaleLimit => offer.FlashSale!.CanBuy,
                    _ => null,
                }, reason));
        }

        return new CartView(new CartResponse(lines, itemsTotal, shippingTotal, itemsTotal + shippingTotal), offers);
    }
}
