namespace MicroCommerce.ApiService.Features.Accounts;

/// <summary>Authorization policies. Keycloak says who an Account is and whether it is an Admin.</summary>
public static class AuthPolicies
{
    public const string Admin = nameof(Admin);

    /// <summary>The Keycloak realm role, emitted in the access token's <c>roles</c> claim.</summary>
    public const string AdminRole = "admin";
}
