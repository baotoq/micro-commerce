using FastEndpoints;

namespace MicroCommerce.ApiService.Features.Accounts;

/// <summary>Running the shop: <c>/api/admin/*</c>, Admins only (401 anonymous, 403 otherwise).</summary>
public sealed class AdminGroup : Group
{
    public AdminGroup()
    {
        Configure("admin", ep => ep.Policies(AuthPolicies.Admin));
    }
}
