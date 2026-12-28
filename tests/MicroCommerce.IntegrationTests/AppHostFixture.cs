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

    public static readonly TimeSpan PaymentWindow = TimeSpan.FromSeconds(5);

    private string _originalWorkingDirectory = null!;

    public DistributedApplication App { get; private set; } = null!;

    public string BuyerPassword { get; } = NewSecret();

    public string AdminPassword { get; } = NewSecret();

    public HttpClient CartClient { get; private set; } = null!;

    public HttpClient InventoryClient { get; private set; } = null!;

    /// <summary>A client for where Checkout listens now: a restart moves it to another port.</summary>
    public HttpClient CheckoutClient => App.CreateHttpClient("checkout", "http");

    public HttpClient CatalogClient { get; private set; } = null!;

    public HttpClient KeycloakClient { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        using var cts = new CancellationTokenSource(StartupTimeout);
        _originalWorkingDirectory = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(Path.GetFullPath("../../../../../src/aspire/MicroCommerce.AppHost", AppContext.BaseDirectory));

        var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.MicroCommerce_AppHost>(
            [
                "--EphemeralResources=true",
                $"--Parameters:dev-buyer-password={BuyerPassword}",
                $"--Parameters:dev-admin-password={AdminPassword}",
                $"--Parameters:dapr-app-api-token={NewSecret()}",
            ],
            cts.Token);

        // Short enough to watch an Order expire on its own timer (OrderExpiryTests).
        builder.CreateResourceBuilder((IResourceWithEnvironment)builder.Resources.Single(r => r.Name == "checkout"))
            .WithEnvironment("PAYMENT_WINDOW", PaymentWindow.TotalSeconds + "s");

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
