namespace MicroCommerce.ApiService.Infrastructure;

/// <summary>
/// The 409 and 503 problems the contract names. Each carries a <c>type</c> the web app branches on
/// (contracts/http-api.md, "Conflict types").
/// </summary>
public static class Problems
{
    public const string StockVersionConflict = "stock-version-conflict";
    public const string CatalogUnavailable = "catalog-unavailable";
    public const string CartConflict = "cart-conflict";
    public const string CartEmpty = "cart-empty";
    public const string CartLinesNotBuyable = "cart-lines-not-buyable";
    public const string OrderOpen = "order-open";
    public const string OrderTotalChanged = "order-total-changed";
    public const string OrderUnavailable = "order-unavailable";
    public const string OrderNotPaid = "order-not-paid";

    private static readonly Dictionary<string, string> Titles = new()
    {
        [StockVersionConflict] = "The stock changed since it was read. Reload and try again.",
        [CartConflict] = "The Cart changed since it was read. Reload and try again.",
        [CartEmpty] = "The Cart is empty.",
        [CartLinesNotBuyable] = "Some Cart lines can't be bought. Review the Cart and try again.",
        [OrderOpen] = "This Account already has an Order awaiting payment.",
        [OrderTotalChanged] = "The total changed. Review the Cart and try again.",
        [OrderNotPaid] = "Only a Paid Order can be marked as Delivered.",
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

    /// <summary>A 503: Catalog has the names and the prices, and it can't be reached now. Nothing changed.</summary>
    public static IResult CatalogUnavailableResult() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Prices can't be shown right now. Try again in a moment.",
            type: CatalogUnavailable);
}
