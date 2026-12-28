namespace MicroCommerce.ApiService.Infrastructure;

/// <summary>
/// The 409 and 503 problems the contract names. Each carries a <c>type</c> the web app branches on
/// (contracts/http-api.md, "Conflict types").
/// </summary>
public static class Problems
{
    public const string ProductVersionConflict = "product-version-conflict";
    public const string CategoryHasProducts = "category-has-products";
    public const string CategoryHasChildren = "category-has-children";
    public const string CategoryNameTaken = "category-name-taken";
    public const string ImageLimitReached = "image-limit-reached";
    public const string CartConflict = "cart-conflict";
    public const string CartEmpty = "cart-empty";
    public const string CartLinesNotBuyable = "cart-lines-not-buyable";
    public const string OrderOpen = "order-open";
    public const string OrderTotalChanged = "order-total-changed";
    public const string OrderUnavailable = "order-unavailable";
    public const string OrderPaid = "order-paid";
    public const string OrderCancelled = "order-cancelled";
    public const string OrderNotPaid = "order-not-paid";
    public const string PaymentUnavailable = "payment-unavailable";
    public const string SimulatedPaymentDecided = "simulated-payment-decided";

    private static readonly Dictionary<string, string> Titles = new()
    {
        [ProductVersionConflict] = "The Product changed since it was read. Reload and try again.",
        [CategoryHasProducts] = "The Category holds Products.",
        [CategoryHasChildren] = "The Category has child Categories.",
        [CategoryNameTaken] = "A sibling Category already has that name.",
        [ImageLimitReached] = "A Product can have at most 9 images.",
        [CartConflict] = "The Cart changed since it was read. Reload and try again.",
        [CartEmpty] = "The Cart is empty.",
        [CartLinesNotBuyable] = "Some Cart lines can't be bought. Review the Cart and try again.",
        [OrderOpen] = "This Account already has an Order awaiting payment.",
        [OrderTotalChanged] = "The total changed. Review the Cart and try again.",
        [OrderPaid] = "This Order is already Paid.",
        [OrderCancelled] = "The payment window has closed, so this Order was cancelled.",
        [OrderNotPaid] = "Only a Paid Order can be marked as Delivered.",
        [SimulatedPaymentDecided] = "This payment was already decided.",
    };

    /// <summary>A 409 Conflict with one of the contract's conflict types.</summary>
    public static IResult Conflict(string type, Dictionary<string, object?>? extensions = null) =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: Titles[type], type: type, extensions: extensions);

    /// <summary>A 503: the workflow that carries it out can't be started now, so nothing changed.</summary>
    public static IResult OrderUnavailableResult() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "This can't be done right now. Try again in a moment.",
            type: OrderUnavailable);

    /// <summary>A 503: the payment provider can't be reached, so nothing was started.</summary>
    public static IResult PaymentUnavailableResult() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Payment isn't available right now. Try again in a moment.",
            type: PaymentUnavailable);
}
