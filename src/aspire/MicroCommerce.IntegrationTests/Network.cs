using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace MicroCommerce.IntegrationTests;

internal static class Network
{
    /// <summary>The port answers on this machine, but not at the address that other machines in its network use.</summary>
    public static async Task ShouldBeClosedToOthersAsync(int port, CancellationToken ct)
    {
        var address = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address)
            .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a));
        Assert.SkipWhen(address is null, "This machine has no address in a network.");

        using var here = new TcpClient();
        await here.ConnectAsync(IPAddress.Loopback, port, ct);
        using var fromOutside = new TcpClient();
        await Should.ThrowAsync<SocketException>(async () => await fromOutside.ConnectAsync(address, port, ct));
    }
}
