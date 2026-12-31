using System.Globalization;

namespace MicroCommerce.IntegrationTests;

/// <summary>Other machines reach no service of the shop that runs on this one. That the gateway does, GatewayTests shows.</summary>
public class ServicePortTests(AppHostFixture fixture)
{
    [Theory]
    [InlineData("payment", "PORT")]
    [InlineData("payment", "GRPC_PORT")]
    [InlineData("media", "PORT")]
    [InlineData("notifications", "PORT")]
    [InlineData("catalog", "PORT")]
    [InlineData("catalog", "GRPC_PORT")]
    [InlineData("checkout", "PORT")]
    [InlineData("cart", "Grpc__Port")]
    [InlineData("inventory", "Grpc__Port")]
    public async Task Another_machine_cannot_reach_the_service(string service, string port)
    {
        var ct = TestContext.Current.CancellationToken;
        await fixture.App.ResourceNotifications.WaitForResourceHealthyAsync(service, ct);

        await Network.ShouldBeClosedToOthersAsync(Port(service, port), ct);
    }

    /// <summary>Where the service itself listens. The endpoint of its resource is a proxy of Aspire's, which is always closed to others.</summary>
    private int Port(string service, string variable)
    {
        fixture.App.ResourceNotifications.TryGetCurrentState(service, out var running).ShouldBeTrue();
        return int.Parse(running.Snapshot.EnvironmentVariables.Single(v => v.Name == variable).Value!, CultureInfo.InvariantCulture);
    }
}
