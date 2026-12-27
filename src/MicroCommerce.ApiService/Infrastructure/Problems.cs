namespace MicroCommerce.ApiService.Infrastructure;

/// <summary>
/// The 409, 403 and 503 problems the contract names. Each carries a <c>type</c> the web app branches on
/// (contracts/http-api.md, "Conflict types").
/// </summary>
public static class Problems
{
    public const string MerchantExists = "merchant-exists";
    public const string ShopNameTaken = "shop-name-taken";
    public const string ShopVersionConflict = "shop-version-conflict";
    public const string ProductVersionConflict = "product-version-conflict";
    public const string ProductRemoved = "product-removed";
    public const string CategoryHasProducts = "category-has-products";
    public const string CategoryHasChildren = "category-has-children";
    public const string CategoryNameTaken = "category-name-taken";
    public const string ImageLimitReached = "image-limit-reached";
    public const string FlashSaleOverlap = "flash-sale-overlap";
    public const string FlashSalePrice = "flash-sale-price";
    public const string CartConflict = "cart-conflict";
    public const string CartEmpty = "cart-empty";
    public const string CartLinesNotBuyable = "cart-lines-not-buyable";
    public const string CheckoutOpen = "checkout-open";
    public const string CheckoutTotalChanged = "checkout-total-changed";
    public const string CheckoutUnavailable = "checkout-unavailable";
    public const string VoucherCodeTaken = "voucher-code-taken";
    public const string VoucherVersionConflict = "voucher-version-conflict";
    public const string VouchersNotUsable = "vouchers-not-usable";
    public const string CheckoutPaid = "checkout-paid";
    public const string CheckoutExpired = "checkout-expired";
    public const string PaymentUnavailable = "payment-unavailable";
    public const string SimulatedPaymentDecided = "simulated-payment-decided";
    public const string MerchantRequired = "merchant-required";
    public const string TrafficUnavailable = "traffic-unavailable";

    private static readonly Dictionary<string, string> Titles = new()
    {
        [MerchantExists] = "This Account already owns a Merchant.",
        [ShopNameTaken] = "That Shop name is taken.",
        [ShopVersionConflict] = "The Shop changed since it was read. Reload and try again.",
        [ProductVersionConflict] = "The Product changed since it was read. Reload and try again.",
        [ProductRemoved] = "A Platform Operator removed this Product, so it can't be changed.",
        [CategoryHasProducts] = "The Category holds Products.",
        [CategoryHasChildren] = "The Category has child Categories.",
        [CategoryNameTaken] = "A sibling Category already has that name.",
        [ImageLimitReached] = "A Product can have at most 9 images.",
        [FlashSaleOverlap] = "A Variant is already in another Flash Sale at that time.",
        [FlashSalePrice] = "The price must stay above the Flash Sale price until the Flash Sale ends.",
        [CartConflict] = "The Cart changed since it was read. Reload and try again.",
        [CartEmpty] = "The Cart is empty.",
        [CartLinesNotBuyable] = "Some Cart lines can't be bought. Review the Cart and try again.",
        [CheckoutOpen] = "This Account already has a Checkout awaiting payment.",
        [VoucherCodeTaken] = "Another of your Vouchers has that code.",
        [VoucherVersionConflict] = "The Voucher changed since it was read. Reload and try again.",
        [VouchersNotUsable] = "A Voucher can't be used. Remove it and try again.",
        [CheckoutTotalChanged] = "The total changed. Review the Cart and try again.",
        [CheckoutPaid] = "This Checkout is already Paid.",
        [CheckoutExpired] = "The payment window has closed, so this Checkout can't be paid any more.",
        [SimulatedPaymentDecided] = "This payment was already decided.",
    };

    /// <summary>A 409 Conflict with one of the contract's conflict types.</summary>
    public static IResult Conflict(string type, Dictionary<string, object?>? extensions = null) =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: Titles[type], type: type, extensions: extensions);

    /// <summary>A 503: the payment window can't be started now, so nothing was placed.</summary>
    public static IResult CheckoutUnavailableResult() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Checkouts can't be placed right now. Try again in a moment.",
            type: CheckoutUnavailable);

    /// <summary>A 503: the payment provider can't be reached, so nothing was started.</summary>
    public static IResult PaymentUnavailableResult() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Payment isn't available right now. Try again in a moment.",
            type: PaymentUnavailable);

    /// <summary>A 403 for a signed-in Account that owns no Merchant.</summary>
    public static IResult MerchantRequiredResult() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status403Forbidden,
            title: "Open a Merchant to use the Merchant Centre.",
            type: MerchantRequired);

    /// <summary>A 503 while the Traffic Overview's figures can't be read (030 FR-009).</summary>
    public static IResult TrafficUnavailableResult() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Traffic figures aren't available right now. Try again in a moment.",
            type: TrafficUnavailable);
}
