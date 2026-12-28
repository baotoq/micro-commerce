using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MicroCommerce.E2ETests;

/// <summary>
/// Starts the whole AppHost once for the run, with throwaway containers and random passwords, and
/// one Chromium browser (research R2–R4). The web app is pinned to port 5174, the dev realm's second
/// redirect URI, so the suite can run next to a developer's own shop on 5173 and 8080.
/// Copied from the integration tests' AppHostFixture rather than shared, because it differs in the
/// web port, the Keycloak admin password, the pre-flight checks and the resources it waits for.
/// </summary>
public class ShopFixture : IAsyncLifetime
{
    public const int WebPort = 5174;

    private static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(5);
    private static readonly string[] Resources = ["inventory", "cart", "catalog", "checkout", "keycloak", "temporal", "web", "notifications", "media", "payment", "mailpit"];

    private string? _originalWorkingDirectory;
    private IPlaywright? _playwright;

    /// <summary>Screenshots and traces of failed tests, next to the run's reports. Git-ignored (FR-020).</summary>
    public static string EvidenceDirectory { get; } = Path.GetFullPath("../../../../../TestResults/e2e", AppContext.BaseDirectory);

    public DistributedApplication App { get; private set; } = null!;

    public IBrowser Browser { get; private set; } = null!;

    public HttpClient CartClient { get; private set; } = null!;

    public HttpClient InventoryClient { get; private set; } = null!;

    public HttpClient CatalogClient { get; private set; } = null!;

    public HttpClient CheckoutClient { get; private set; } = null!;

    public HttpClient MediaClient { get; private set; } = null!;

    public HttpClient KeycloakClient { get; private set; } = null!;

    /// <summary>The web app's address, <c>http://localhost:5174</c>.</summary>
    public string WebUrl { get; } = $"http://localhost:{WebPort}";

    /// <summary>The identity provider's origin as the browser sees it, for example <c>http://localhost:49152</c>.</summary>
    public string KeycloakUrl { get; private set; } = null!;

    /// <summary>Mailpit, which catches every email of the run. Its address also opens in the browser.</summary>
    public HttpClient MailpitClient { get; private set; } = null!;

    public TestAccounts Accounts { get; private set; } = null!;

    // Random per run and never logged (FR-009). Passed to the AppHost as parameters.
    internal string BuyerPassword { get; } = NewSecret();

    internal string AdminPassword { get; } = NewSecret();

    internal string KeycloakAdminPassword { get; } = NewSecret();

    public async ValueTask InitializeAsync()
    {
        await PreflightAsync();

        // Only this run's evidence: an old trace next to a passed test would mislead.
        if (Directory.Exists(EvidenceDirectory)) Directory.Delete(EvidenceDirectory, recursive: true);

        using var cts = new CancellationTokenSource(StartupTimeout);
        _originalWorkingDirectory = Directory.GetCurrentDirectory();
        Directory.SetCurrentDirectory(Path.GetFullPath("../../../../../src/aspire/MicroCommerce.AppHost", AppContext.BaseDirectory));

        var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.MicroCommerce_AppHost>(
            [
                "--EphemeralResources=true",
                $"--WebPort={WebPort}",
                $"--Parameters:dev-buyer-password={BuyerPassword}",
                $"--Parameters:dev-admin-password={AdminPassword}",
                $"--Parameters:dapr-app-api-token={NewSecret()}",
                $"--Parameters:keycloak-password={KeycloakAdminPassword}",
            ],
            cts.Token);

        builder.Services.AddLogging(logging =>
        {
            logging.SetMinimumLevel(LogLevel.Information);
            logging.AddFilter("Aspire.", LogLevel.Warning);
        });
        builder.Services.ConfigureHttpClientDefaults(http => http.AddStandardResilienceHandler());

        App = await builder.BuildAsync(cts.Token);
        await App.StartAsync(cts.Token);

        // One wait per resource, so a timeout names the resource that never became healthy (FR-003).
        await Task.WhenAll(Resources.Select(name => WaitHealthyAsync(name, cts.Token)));

        var web = App.GetEndpoint("web", "http");
        web.Port.ShouldBe(WebPort, "The web app must be on the port the dev realm registers for the e2e suite.");
        KeycloakUrl = App.GetEndpoint("keycloak", "http").GetLeftPart(UriPartial.Authority);

        CartClient = App.CreateHttpClient("cart", "http");
        InventoryClient = App.CreateHttpClient("inventory", "http");
        CatalogClient = App.CreateHttpClient("catalog", "http");
        CheckoutClient = App.CreateHttpClient("checkout", "http");
        MediaClient = App.CreateHttpClient("media", "http");
        KeycloakClient = App.CreateHttpClient("keycloak", "http");
        MailpitClient = App.CreateHttpClient("mailpit", "http");
        Accounts = new TestAccounts(this);

        // Installs Chromium into the per-user Playwright cache on first use; a no-op afterwards (research R4).
        var installed = Microsoft.Playwright.Program.Main(["install", "chromium"]);
        if (installed != 0) throw new InvalidOperationException($"Chromium install failed (exit code {installed}).");

        _playwright = await Playwright.CreateAsync();
        Browser = await _playwright.Chromium.LaunchAsync(new()
        {
            Headless = Environment.GetEnvironmentVariable("HEADED") != "1",
        });
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (Browser is not null) await Browser.DisposeAsync();
            _playwright?.Dispose();
            CartClient?.Dispose();
            InventoryClient?.Dispose();
            CatalogClient?.Dispose();
            CheckoutClient?.Dispose();
            MediaClient?.Dispose();
            KeycloakClient?.Dispose();
            MailpitClient?.Dispose();
            if (App is not null) await App.DisposeAsync();
        }
        finally
        {
            if (_originalWorkingDirectory is not null) Directory.SetCurrentDirectory(_originalWorkingDirectory);
        }
    }

    private async Task WaitHealthyAsync(string name, CancellationToken ct)
    {
        try
        {
            await App.ResourceNotifications.WaitForResourceHealthyAsync(name, ct);
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException($"Resource '{name}' did not become healthy within {StartupTimeout.TotalMinutes:0} minutes.");
        }
    }

    /// <summary>Stops before anything starts, naming the missing prerequisite (FR-005).</summary>
    private static async Task PreflightAsync()
    {
        // Matches Aspire's own choice of container runtime.
        var runtime = string.Equals(Environment.GetEnvironmentVariable("ASPIRE_CONTAINER_RUNTIME"), "podman", StringComparison.OrdinalIgnoreCase)
            ? "podman"
            : "docker";

        if (!await SucceedsAsync(runtime, "info"))
            throw new InvalidOperationException($"Container runtime not running: start {runtime} and run again.");

        if (!await SucceedsAsync("dapr", "--version"))
            throw new InvalidOperationException("Dapr CLI not installed: run `dapr init --slim`.");

        if (!await SucceedsAsync("cargo", "--version"))
            throw new InvalidOperationException("Rust not installed: see README.md.");

        if (!await SucceedsAsync("uv", "--version"))
            throw new InvalidOperationException("uv not installed: see README.md.");

        if (PortInUse(WebPort))
            throw new InvalidOperationException($"Port {WebPort} is in use: the e2e suite serves the web app there. Free the port and run again.");
    }

    private static async Task<bool> SucceedsAsync(string fileName, string arguments)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(fileName, arguments)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            });
            if (process is null) return false;

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            // Drain the pipes so a chatty command can't block on a full buffer.
            var drain = Task.WhenAll(process.StandardOutput.ReadToEndAsync(timeout.Token), process.StandardError.ReadToEndAsync(timeout.Token));
            await process.WaitForExitAsync(timeout.Token);
            await drain;
            return process.ExitCode == 0;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or OperationCanceledException)
        {
            return false;
        }
    }

    private static bool PortInUse(int port)
    {
        // Vite may listen on IPv4 or IPv6 loopback, so check both.
        foreach (var address in new[] { IPAddress.Loopback, IPAddress.IPv6Loopback })
        {
            // Some containers have no IPv6, and creating the socket would throw.
            if (address.AddressFamily == AddressFamily.InterNetworkV6 && !Socket.OSSupportsIPv6) continue;

            try
            {
                using var client = new TcpClient(address.AddressFamily);
                if (client.ConnectAsync(address, port).Wait(TimeSpan.FromMilliseconds(500)) && client.Connected) return true;
            }
            catch (AggregateException)
            {
                // Connection refused: nothing listens on this address.
            }
        }

        return false;
    }

    private static string NewSecret() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
}
