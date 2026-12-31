namespace MicroCommerce.AppHost;

/// <summary>
/// The feature flags: flagd, with the file src/flags/flags.json. It looks at the file every second and tells the services
/// what changed, so a flag is turned by saving the file, and nothing restarts.
/// </summary>
internal static class FeatureFlags
{
    /// <summary>Services get the flags at its endpoint "sync", over gRPC.</summary>
    public static IResourceBuilder<ContainerResource> AddFlags(this IDistributedApplicationBuilder builder) => builder
        .AddContainer("flags", "ghcr.io/open-feature/flagd", "v0.19.0")
        // The folder, not the file: many editors save by putting a new file in the old one's place, which a mounted file doesn't follow.
        .WithBindMount("../../flags", "/flags", isReadOnly: true)
        .WithArgs("start", "--uri", "file:/flags/flags.json")
        .WithHttpEndpoint(targetPort: 8015, name: "sync")
        .WithHttpEndpoint(targetPort: 8014, name: "management")
        .WithHttpHealthCheck("/readyz", endpointName: "management");
}
