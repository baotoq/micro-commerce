using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MicroCommerce.IntegrationTests;

/// <summary>
/// Starts the whole AppHost once for all tests in the assembly, with throwaway containers and random
/// ports (<c>--EphemeralResources=true</c>). The seeded passwords and the Dapr app token are random
/// per run, so nothing secret is committed.
/// </summary>
public class AppHostFixture : IAsyncLifetime
{
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(5);

    /// <summary>Long enough for a service to crash and come back within it, and short enough to wait for its end.</summary>
    public static readonly TimeSpan PaymentWindow = TimeSpan.FromSeconds(30);

    /// <summary>How long after the payment window the stock stays held if Checkout's saga never took over.</summary>
    public static readonly TimeSpan ReservationGrace = TimeSpan.FromSeconds(2);

    private string _originalWorkingDirectory = null!;

    public DistributedApplication App { get; private set; } = null!;

    public string BuyerPassword { get; } = NewSecret();

    public string AdminPassword { get; } = NewSecret();

    public HttpClient CartClient { get; private set; } = null!;

    public HttpClient InventoryClient { get; private set; } = null!;

    public HttpClient CatalogClient { get; private set; } = null!;

    public HttpClient KeycloakClient { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        using var cts = new CancellationTokenSource(StartupTimeout);
        _originalWorkingDirectory = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(Path.GetFullPath("../../../../MicroCommerce.AppHost", AppContext.BaseDirectory));
        // Dapr sidecars find each other at this machine's address in its network. A proxy, if there is one, can't reach that.
        var addresses = await Dns.GetHostAddressesAsync(Dns.GetHostName(), cts.Token);
        Environment.SetEnvironmentVariable("NO_PROXY", string.Join(',', [Environment.GetEnvironmentVariable("NO_PROXY"), .. addresses.Select(a => a.ToString())]));

        var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.MicroCommerce_AppHost>(
            [
                "--EphemeralResources=true",
                $"--Parameters:dev-buyer-password={BuyerPassword}",
                $"--Parameters:dev-admin-password={AdminPassword}",
                $"--Parameters:dapr-app-api-token={NewSecret()}",
            ],
            cts.Token);

        builder.CreateResourceBuilder((IResourceWithEnvironment)builder.Resources.Single(r => r.Name == "checkout"))
            .WithEnvironment("PAYMENT_WINDOW", PaymentWindow.TotalSeconds + "s")
            .WithEnvironment("RESERVATION_GRACE", ReservationGrace.TotalSeconds + "s");

        builder.Services.AddLogging(logging =>
        {
            logging.SetMinimumLevel(LogLevel.Information);
            logging.AddFilter("Aspire.", LogLevel.Warning);
        });
        builder.Services.ConfigureHttpClientDefaults(http => http.AddStandardResilienceHandler());

        App = await builder.BuildAsync(cts.Token);
        await App.StartAsync(cts.Token);
        await Task.WhenAll(
            App.ResourceNotifications.WaitForResourceHealthyAsync("cart", cts.Token),
            App.ResourceNotifications.WaitForResourceHealthyAsync("inventory", cts.Token),
            App.ResourceNotifications.WaitForResourceHealthyAsync("catalog", cts.Token),
            App.ResourceNotifications.WaitForResourceHealthyAsync("payment", cts.Token),
            App.ResourceNotifications.WaitForResourceHealthyAsync("checkout", cts.Token),
            App.ResourceNotifications.WaitForResourceHealthyAsync("keycloak", cts.Token),
            App.ResourceNotifications.WaitForResourceHealthyAsync("temporal", cts.Token));

        CartClient = App.CreateHttpClient("cart", "http");
        InventoryClient = App.CreateHttpClient("inventory", "http");
        CatalogClient = App.CreateHttpClient("catalog", "http");
        KeycloakClient = App.CreateHttpClient("keycloak", "http");
    }

    /// <summary>Kills a service and everything it started, as a crash or a lost machine does: nothing is finished or said goodbye to.</summary>
    public async Task CrashAsync(string service, CancellationToken ct)
    {
        App.ResourceNotifications.TryGetCurrentState(service, out var running).ShouldBeTrue();
        var pid = Convert.ToInt32(running.Snapshot.Properties.Single(p => p.Name == "executable.pid").Value, CultureInfo.InvariantCulture);
        using (var process = Process.GetProcessById(pid)) process.Kill(entireProcessTree: true);
        await App.ResourceNotifications.WaitForResourceAsync(service, KnownResourceStates.TerminalStates, ct);
    }

    /// <summary>Starts a service that crashed, and waits until it is well.</summary>
    public async Task BringBackAsync(string service, CancellationToken ct)
    {
        var started = await App.ResourceCommands.ExecuteCommandAsync(service, KnownResourceCommands.StartCommand, ct);
        started.Success.ShouldBeTrue(started.Message);
        await App.ResourceNotifications.WaitForResourceHealthyAsync(service, ct);
    }

    public async ValueTask DisposeAsync()
    {
        CartClient?.Dispose();
        InventoryClient?.Dispose();
        CatalogClient?.Dispose();
        KeycloakClient?.Dispose();
        try
        {
            if (App is not null) await App.DisposeAsync();
        }
        finally
        {
            if (_originalWorkingDirectory is not null) Directory.SetCurrentDirectory(_originalWorkingDirectory);
        }
    }

    private static string NewSecret() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
}
