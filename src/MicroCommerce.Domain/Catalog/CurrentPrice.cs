namespace MicroCommerce.Domain.Catalog;

/// <summary>
/// A Variant's part in a Flash Sale that is running now. <paramref name="SoldToAccount"/> is what the
/// Account asking already bought at this price; 0 for a visitor.
/// </summary>
public sealed record RunningOffer(
    FlashSaleId FlashSaleId, Money Price, int Units, int Sold, DateTimeOffset EndsAt, int? LimitPerAccount, int SoldToAccount);

/// <summary>The Flash Sale behind a Variant's price now.</summary>
/// <param name="Remaining">How many are left at this price, for everyone.</param>
/// <param name="CanBuy">How many of them this Account can still buy.</param>
public sealed record FlashSaleTerms(FlashSaleId FlashSaleId, Money NormalPrice, int Remaining, int CanBuy, DateTimeOffset EndsAt);

/// <summary>What a Variant costs now and how many can be bought (022 FR-010).</summary>
public sealed record CurrentPrice(Money Price, int Availability, FlashSaleTerms? FlashSale)
{
    /// <summary>
    /// The Flash Sale price while it runs and has units left, the normal price otherwise. A Flash Sale
    /// price that isn't lower never applies, whatever the Merchant did to the normal price meanwhile.
    /// </summary>
    public static CurrentPrice Of(Money normalPrice, int availability, RunningOffer? offer)
    {
        if (offer is null || offer.Sold >= offer.Units || offer.Price.Value >= normalPrice.Value)
            return new CurrentPrice(normalPrice, availability, null);

        var remaining = Math.Min(offer.Units - offer.Sold, availability);
        var canBuy = offer.LimitPerAccount is { } limit ? Math.Clamp(limit - offer.SoldToAccount, 0, remaining) : remaining;
        return new CurrentPrice(offer.Price, availability, new FlashSaleTerms(offer.FlashSaleId, normalPrice, remaining, canBuy, offer.EndsAt));
    }
}
