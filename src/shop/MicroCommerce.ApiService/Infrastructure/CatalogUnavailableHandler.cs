using MicroCommerce.ApiService.Features.Buying.Catalog;
using Microsoft.AspNetCore.Diagnostics;

namespace MicroCommerce.ApiService.Infrastructure;

/// <summary>Turns a call that needed Catalog while it was away into a 503 that says so (037 SR-009).</summary>
public sealed class CatalogUnavailableHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not CatalogUnavailableException) return false;
        await Problems.CatalogUnavailableResult().ExecuteAsync(httpContext);
        return true;
    }
}
