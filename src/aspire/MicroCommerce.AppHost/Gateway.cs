namespace MicroCommerce.AppHost;

/// <summary>
/// The API gateway: Envoy, with the configuration in src/gateway. After a change there, restart the resource "gateway" in the
/// dashboard; the rest of the shop can keep running.
/// </summary>
internal static class Gateway
{
    public static IResourceBuilder<ContainerResource> AddGateway(this IDistributedApplicationBuilder builder, int? port) => builder
        .AddContainer("gateway", "envoyproxy/envoy", "v1.40.2")
        .WithContainerFiles("/etc/envoy", "../../gateway")
        .WithEntrypoint("/bin/sh")
        .WithArgs("/etc/envoy/start.sh")
        .WithHttpEndpoint(port, targetPort: 8080, name: "http")
        .WithHttpHealthCheck("/health");

    /// <summary>Tells the configuration where a service is, as ${NAME_HOST} and ${NAME_PORT}.</summary>
    public static IResourceBuilder<ContainerResource> KnowsWhere(this IResourceBuilder<ContainerResource> gateway, string name, EndpointReference service) => gateway
        .WithEnvironment($"{name}_HOST", service.Property(EndpointProperty.Host))
        .WithEnvironment($"{name}_PORT", service.Property(EndpointProperty.Port));
}
