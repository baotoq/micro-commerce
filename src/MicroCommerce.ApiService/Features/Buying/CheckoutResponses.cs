using MicroCommerce.Domain.Buying;

namespace MicroCommerce.ApiService.Features.Buying;

public sealed record DeliveryAddressDto(string RecipientName, string Phone, string Street, string Ward, string Province);

public sealed record OrderLineResponse(
    Guid VariantId, Guid ProductId, string ProductName, IReadOnlyList<string> OptionValues, long UnitPrice, int Quantity);

public sealed record CheckoutMerchantResponse(
    Guid MerchantId, string ShopName, long Subtotal, string? VoucherCode, long Discount, long ShippingFee, IReadOnlyList<OrderLineResponse> Lines);

public sealed record CheckoutResponse(
    Guid Id,
    string Status,
    DateTimeOffset PlacedAt,
    DateTimeOffset ExpiresAt,
    DeliveryAddressDto DeliveryAddress,
    long ItemsTotal,
    long DiscountTotal,
    long ShippingTotal,
    long Total,
    IReadOnlyList<CheckoutMerchantResponse> Merchants)
{
    public static CheckoutResponse From(Checkout c) => new(
        c.Id.Value,
        c.Status.ToString(),
        c.PlacedAt,
        c.ExpiresAt,
        new DeliveryAddressDto(
            c.DeliveryAddress.RecipientName, c.DeliveryAddress.Phone, c.DeliveryAddress.Street, c.DeliveryAddress.Ward, c.DeliveryAddress.Province),
        c.ItemsTotal.Value,
        c.DiscountTotal?.Value ?? 0,
        c.ShippingTotal.Value,
        c.Total.Value,
        c.Merchants.Select(m => new CheckoutMerchantResponse(
            m.MerchantId.Value,
            m.ShopName,
            m.Subtotal.Value,
            m.VoucherCode?.Value,
            m.Discount?.Value ?? 0,
            m.ShippingFee.Value,
            c.Lines.Where(l => l.MerchantId == m.MerchantId)
                .Select(l => new OrderLineResponse(l.VariantId.Value, l.ProductId.Value, l.ProductName, l.OptionValues, l.UnitPrice.Value, l.Quantity))
                .ToList())).ToList());
}

/// <summary>A Cart line that stopped a Checkout from being placed (contracts/http-api.md).</summary>
public sealed record CheckoutLineProblem(Guid VariantId, CartLineReason Reason, int? Availability);
