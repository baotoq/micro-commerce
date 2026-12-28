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

    private static readonly Dictionary<string, string> Titles = new()
    {
        [StockVersionConflict] = "The stock changed since it was read. Reload and try again.",
        [CartConflict] = "The Cart changed since it was read. Reload and try again.",
    };

    /// <summary>A 409 Conflict with one of the contract's conflict types.</summary>
    public static IResult Conflict(string type) =>
        TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: Titles[type], type: type);

    /// <summary>A 503: Catalog has the names and the prices, and it can't be reached now. Nothing changed.</summary>
    public static IResult CatalogUnavailableResult() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Prices can't be shown right now. Try again in a moment.",
            type: CatalogUnavailable);
}
