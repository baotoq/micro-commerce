namespace MicroCommerce.AppHost;

internal static class AccessTokens
{
    /// <summary>Tells a service whose access tokens it accepts. The API's own settings come from its Authentication section.</summary>
    public static IResourceBuilder<T> WithAccessTokensOf<T>(this IResourceBuilder<T> service, ReferenceExpression issuer) where T : IResourceWithEnvironment =>
        service.WithEnvironment("OIDC_AUTHORITY", issuer).WithEnvironment("OIDC_AUDIENCE", "micro-commerce-api");
}
