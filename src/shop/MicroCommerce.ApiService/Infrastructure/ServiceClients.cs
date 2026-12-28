using Grpc.Core;
using Microsoft.Extensions.Options;

namespace MicroCommerce.ApiService.Infrastructure;

/// <summary>Where another service is, and what proves to it that a call comes from here.</summary>
public sealed class ServiceOptions
{
    public string Address { get; set; } = "http://localhost";

    public string Token { get; set; } = "";
}

public static class ServiceClients
{
    /// <summary>Adds the gRPC client of the service that the configuration section <paramref name="service"/> describes.</summary>
    public static void AddServiceClient<TClient>(this IServiceCollection services, string service) where TClient : ClientBase
    {
        services.AddOptions<ServiceOptions>(service).BindConfiguration(service);
        services.AddGrpcClient<TClient>((sp, o) => o.Address = new Uri(OptionsOf(sp).Address))
            // gRPC sends the token over plain HTTP too, as it stays inside the cluster.
            .ConfigureChannel(o => o.UnsafeUseInsecureChannelCallCredentials = true)
            .AddCallCredentials((_, metadata, sp) =>
            {
                metadata.Add("Authorization", $"Bearer {OptionsOf(sp).Token}");
                return Task.CompletedTask;
            });

        ServiceOptions OptionsOf(IServiceProvider sp) => sp.GetRequiredService<IOptionsMonitor<ServiceOptions>>().Get(service);
    }
}
