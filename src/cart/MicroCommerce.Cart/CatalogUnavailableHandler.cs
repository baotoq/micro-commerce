using MicroCommerce.ServiceDefaults;
using Microsoft.AspNetCore.Diagnostics;

namespace MicroCommerce.Carts;

/// <summary>Turns a call that needed Catalog while it was away into a 503 that says so.</summary>
public sealed class CatalogUnavailableHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not CatalogUnavailableException) return false;
        await Problems.Unavailable("catalog-unavailable", "Prices can't be shown right now. Try again in a moment.").ExecuteAsync(httpContext);
        return true;
    }
}
