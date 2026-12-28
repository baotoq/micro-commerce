using FastEndpoints;

namespace MicroCommerce.ApiService.Features.Catalog.Storefront;

/// <summary>
/// Public browsing: <c>/api/shop/*</c> needs no sign-in (Principle IV: explicitly public).
/// Drafts are left out or return 404 instead (038 FR-002).
/// </summary>
public sealed class StorefrontGroup : Group
{
    public StorefrontGroup()
    {
        Configure("shop", ep => ep.AllowAnonymous());
    }
}
