namespace MicroCommerce.AppHost;

/// <summary>
/// The API gateway: Envoy, with the configuration in src/gateway. After a change there, restart the resource "gateway" in the
/// dashboard; the rest of the shop can keep running.
/// </summary>
internal static class Gateway
{
    /// <param name="builder">The shop.</param>
    /// <param name="port">Where the browser opens it.</param>
    /// <param name="pinned">Aspire's testing builder gives other ports to all endpoints but those that aren't proxied.</param>
    public static IResourceBuilder<ContainerResource> AddGateway(this IDistributedApplicationBuilder builder, int? port, bool pinned) => builder
        .AddContainer("gateway", "envoyproxy/envoy", "v1.40.2")
        .WithEntrypoint("/bin/sh")
        .WithArgs("/etc/envoy/start.sh")
        .WithHttpEndpoint(port, targetPort: 8080, name: "http", isProxied: !pinned)
        .WithUrlForEndpoint("http", url => url.DisplayText = "Shop")
        .WithOtlpExporterIfEndpointAvailable(OtlpProtocol.HttpProtobuf)
        .WithCertificateTrustConfiguration(context =>
        {
            context.EnvironmentVariables["TRUSTED_CERTIFICATES"] = context.CertificateBundlePath;
            return Task.CompletedTask;
        })
        .WithHttpHealthCheck("/health");

    /// <summary>
    /// Whose access tokens the gateway lets through. A token names the address at which the browser opened Keycloak. The gateway
    /// itself gets Keycloak's public keys from container to container.
    /// </summary>
    public static IResourceBuilder<ContainerResource> ChecksTokensOf(
        this IResourceBuilder<ContainerResource> gateway, IResourceBuilder<KeycloakResource> keycloak, string realm) => gateway
        .WithEnvironment("OIDC_ISSUER", gateway.ApplicationBuilder.ExecutionContext.IsPublishMode
            ? ReferenceExpression.Create($"{KubernetesDeployment.KeycloakPublicUrl}/realms/{realm}")
            : ReferenceExpression.Create($"{keycloak.Resource.GetEndpoint("http", KnownNetworkIdentifiers.LocalhostNetwork)}/realms/{realm}"))
        .WithEnvironment("KEYCLOAK_HOST", keycloak.GetEndpoint("http").Property(EndpointProperty.Host));

    /// <summary>Tells the configuration where a service is, as ${NAME_HOST} and ${NAME_PORT}.</summary>
    public static IResourceBuilder<ContainerResource> KnowsWhere(this IResourceBuilder<ContainerResource> gateway, string name, EndpointReference service) => gateway
        .WithEnvironment($"{name}_HOST", service.Property(EndpointProperty.Host))
        .WithEnvironment($"{name}_PORT", service.Property(EndpointProperty.Port));
}
