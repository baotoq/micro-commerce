using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace MicroCommerce.IntegrationTests;

/// <summary>Only the service next to it may use a Dapr sidecar, and only for events. That those arrive, the purchases show.</summary>
public class DaprTests(AppHostFixture fixture)
{
    [Theory]
    [InlineData("notifications")]
    [InlineData("payment")]
    [InlineData("checkout")]
    public async Task Another_machine_cannot_reach_the_sidecar(string service)
    {
        var ct = TestContext.Current.CancellationToken;
        var address = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address)
            .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a));
        Assert.SkipWhen(address is null, "This machine has no address in a network.");

        foreach (var name in new[] { "http", "grpc" })
        {
            using var here = new TcpClient();
            await here.ConnectAsync(IPAddress.Loopback, Port(service, name), ct);
            using var fromOutside = new TcpClient();
            await Should.ThrowAsync<SocketException>(async () => await fromOutside.ConnectAsync(address, Port(service, name), ct));
        }
    }

    /// <summary>The port between sidecars stays open to the network, so who calls it has to be refused.</summary>
    [Fact]
    public async Task A_sidecar_calls_no_service_for_another_one()
    {
        using var response = await AskAsync("payment", "/v1.0/invoke/checkout/method/health");

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_sidecar_gives_out_no_environment_variables()
    {
        using var response = await AskAsync("payment", "/v1.0/secrets/secretstore/PATH");

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    private async Task<HttpResponseMessage> AskAsync(string service, string path)
    {
        var ct = TestContext.Current.CancellationToken;
        using var sidecar = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{Port(service, "http")}") };
        return await sidecar.GetAsync(path, ct);
    }

    /// <summary>Where the sidecar itself listens. The endpoint of its resource is a proxy of Aspire's, which is always closed to others.</summary>
    private int Port(string service, string endpoint)
    {
        fixture.App.ResourceNotifications.TryGetCurrentState($"{service}-dapr-cli", out var sidecar).ShouldBeTrue();
        var args = ((IEnumerable<string>)sidecar.Snapshot.Properties.Single(p => p.Name == "executable.args").Value!).ToList();
        return int.Parse(args[args.IndexOf($"--dapr-{endpoint}-port") + 1], CultureInfo.InvariantCulture);
    }
}
