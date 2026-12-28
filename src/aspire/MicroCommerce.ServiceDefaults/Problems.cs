namespace MicroCommerce.ServiceDefaults;

/// <summary>Problems that the web app tells apart by their <c>type</c>.</summary>
public static class Problems
{
    /// <summary>A 409: what was sent is based on something that has changed since.</summary>
    public static IResult Conflict(string type, string title) => Problem(StatusCodes.Status409Conflict, type, title);

    /// <summary>A 503: another service that this needed can't be reached now. Nothing changed.</summary>
    public static IResult Unavailable(string type, string title) => Problem(StatusCodes.Status503ServiceUnavailable, type, title);

    private static IResult Problem(int status, string type, string title) => TypedResults.Problem(statusCode: status, title: title, type: type);
}
