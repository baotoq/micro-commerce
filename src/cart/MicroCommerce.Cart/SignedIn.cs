using System.Security.Claims;
using MicroCommerce.Carts.Domain;

namespace MicroCommerce.Carts;

public static class SignedIn
{
    /// <summary>
    /// The signed-in Account's ID, as the validated token says it. Handlers get it here, never from the request. Keycloak's
    /// <c>sub</c> is a UUID; a token without one doesn't identify an Account.
    /// </summary>
    public static bool TryGetAccountId(this ClaimsPrincipal principal, out AccountId accountId)
    {
        var isAccount = Guid.TryParse(principal.FindFirst("sub")?.Value, out var subject);
        accountId = AccountId.From(subject);
        return isAccount;
    }
}
