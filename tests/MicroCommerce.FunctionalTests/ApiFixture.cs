using System.Security.Cryptography;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;
using MicroCommerce.ApiService.Features.Buying.Payments;
using MicroCommerce.ApiService.Features.SimulatedProvider;
using MicroCommerce.ApiService.Infrastructure.Data;
using MicroCommerce.ApiService.Infrastructure.Messaging;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using Testcontainers.Azurite;
using Testcontainers.PostgreSql;

namespace MicroCommerce.FunctionalTests;

/// <summary>
/// Runs the API in process against real PostgreSQL, ClickHouse, Temporal and Azurite containers, in the Development environment so
/// the OpenAPI document is served. FastEndpoints caches one app per fixture type, so the container
/// starts once per test run, and Testcontainers removes it afterwards.
/// JWT validation trusts <see cref="TestIdentity.SigningKey"/> instead of Keycloak; everything after
/// token validation runs for real. Integration events go to <see cref="Publisher"/>, a substitute,
/// instead of a Dapr sidecar.
/// </summary>
public class ApiFixture : AppFixture<Program>
{
    private PostgreSqlContainer _postgres = null!;
    private IContainer _temporal = null!;
    private AzuriteContainer _azurite = null!;
    private INetwork _network = null!;
    private IContainer _clickHouse = null!;

    // Static: FastEndpoints makes a fixture instance per test class but caches one app.
    private static readonly string AppApiToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    /// <summary>What the sidecar sends as <c>dapr-api-token</c>; random per test run.</summary>
    public string DaprApiToken => AppApiToken;

    /// <summary>Random per test run.</summary>
    internal static readonly string ClickHousePassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    /// <summary>What the payment provider signs its confirmations with; random per test run.</summary>
    public static string PaymentConfirmationKey { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    private static readonly PaymentFaults SharedPaymentFaults = new();

    private static readonly InboxFaults SharedInboxFaults = new();

    private static readonly CapturedLogs SharedLogs = new();

    private static readonly CapturedSpans SharedSpans = new();

    private static readonly CapturedCounters SharedCounters = new();

    private static readonly IIntegrationEventPublisher SharedPublisher = Substitute.For<IIntegrationEventPublisher>();

    /// <summary>Receives the integration events the app publishes; shared by every test class, like the app.</summary>
    public IIntegrationEventPublisher Publisher => SharedPublisher;

    /// <summary>The app's warning-and-above log entries; shared like the app.</summary>
    public CapturedLogs Logs => SharedLogs;

    /// <summary>The spans the app recorded; shared like the app.</summary>
    public CapturedSpans Spans => SharedSpans;

    /// <summary>The app's counters, once its MeterProvider is flushed; shared like the app.</summary>
    public CapturedCounters Counters => SharedCounters;

    /// <summary>Makes the inbox fail once for a chosen message; shared like the app.</summary>
    public InboxFaults InboxFaults => SharedInboxFaults;

    /// <summary>Makes the payment provider unavailable for a chosen Checkout or attempt; shared like the app.</summary>
    public PaymentFaults PaymentFaults => SharedPaymentFaults;

    protected override async ValueTask PreSetupAsync()
    {
        // ClickHouse subscribes to PostgreSQL itself, so the two share a network (030 research R1).
        _network = new NetworkBuilder().Build();
        _postgres = new PostgreSqlBuilder("postgres:18-alpine")
            .WithNetwork(_network)
            .WithNetworkAliases("postgres")
            .WithCommand("-c", "wal_level=logical")
            .Build();
        _temporal = new ContainerBuilder("temporalio/temporal:1.11.0")
            .WithCommand(["server", "start-dev", "--ip", "0.0.0.0"])
            .WithPortBinding(7233, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilExternalTcpPortIsAvailable(7233))
            .Build();
        // Product images (002 research R8). Only the blob service is used.
        _azurite = new AzuriteBuilder("mcr.microsoft.com/azure-storage/azurite:3.38.0").Build();

        // The AppHost's own configuration files, so the tests cover them too.
        _clickHouse = new ContainerBuilder("clickhouse/clickhouse-server:26.12.8.12")
            .WithNetwork(_network)
            .WithResourceMapping(ClickHouseConfig("marketplace-postgres.xml"), DirectoryPath.Of("/etc/clickhouse-server/config.d/"))
            .WithResourceMapping(ClickHouseConfig("traffic-user.xml"), DirectoryPath.Of("/etc/clickhouse-server/users.d/"))
            .WithEnvironment("CLICKHOUSE_USER", "traffic")
            .WithEnvironment("CLICKHOUSE_PASSWORD", ClickHousePassword)
            .WithEnvironment("MC_POSTGRES_HOST", "postgres")
            .WithEnvironment("MC_POSTGRES_PORT", "5432")
            .WithEnvironment("MC_POSTGRES_DATABASE", PostgreSqlBuilder.DefaultDatabase)
            .WithEnvironment("MC_POSTGRES_USER", PostgreSqlBuilder.DefaultUsername)
            .WithEnvironment("MC_POSTGRES_PASSWORD", PostgreSqlBuilder.DefaultPassword)
            .WithPortBinding(8123, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(8123).ForPath("/ping")))
            .Build();

        await Task.WhenAll(_postgres.StartAsync(), _temporal.StartAsync(), _azurite.StartAsync(), _clickHouse.StartAsync());
    }

    private static FilePath ClickHouseConfig(string file) =>
        FilePath.Of(Path.GetFullPath($"../../../../../src/MicroCommerce.AppHost/ClickHouse/{file}", AppContext.BaseDirectory));

    protected override void ConfigureApp(IWebHostBuilder a)
    {
        a.UseEnvironment("Development");
        a.UseSetting("ConnectionStrings:micro-commerce-db", _postgres.GetConnectionString());
        a.UseSetting("ConnectionStrings:blobs", _azurite.GetConnectionString());
        a.UseSetting("ConnectionStrings:clickhouse",
            $"Host=127.0.0.1;Port={_clickHouse.GetMappedPublicPort(8123)};Username=traffic;Password={ClickHousePassword};Timeout=5");
        a.UseSetting("Temporal:Address", $"127.0.0.1:{_temporal.GetMappedPublicPort(7233)}");
        a.UseSetting("APP_API_TOKEN", DaprApiToken);
        a.UseSetting("Payments:ConfirmationKey", PaymentConfirmationKey);
    }

    protected override void ConfigureServices(IServiceCollection s)
    {
        s.AddSingleton(Publisher);
        s.AddSingleton<ILoggerProvider>(SharedLogs);
        s.ConfigureOpenTelemetryTracerProvider(t => t.AddProcessor(SharedSpans));
        s.ConfigureOpenTelemetryMeterProvider(m => m.AddReader(new BaseExportingMetricReader(SharedCounters)));
        s.AddScoped<Inbox>();
        s.AddScoped<IInbox>(sp => new FaultInjectingInbox(sp.GetRequiredService<Inbox>(), SharedInboxFaults));

        s.AddScoped<SimulatedPaymentProvider>();
        s.AddScoped<IPaymentProvider>(sp => new FaultInjectingPaymentProvider(sp.GetRequiredService<SimulatedPaymentProvider>(), SharedPaymentFaults));
        // The app listens on no port here, so the simulated provider's confirmations go to the test server.
        s.AddHttpClient(SimulatedProviderActivities.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(sp => ((TestServer)sp.GetRequiredService<IServer>()).CreateHandler());

        s.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, o =>
        {
            // A static configuration stops JwtBearer from fetching Keycloak's discovery document.
            o.Authority = null;
            o.MetadataAddress = null!;
            o.ConfigurationManager = null;
            o.Configuration = new OpenIdConnectConfiguration { Issuer = TestIdentity.Issuer };
            o.TokenValidationParameters.ValidIssuer = TestIdentity.Issuer;
            o.TokenValidationParameters.ValidAudience = TestIdentity.Audience;
            o.TokenValidationParameters.IssuerSigningKey = TestIdentity.SigningKey;
        });
    }

    // The app migrates itself on startup in Development; wait for it rather than racing it.
    protected override async ValueTask SetupAsync() =>
        await Services.GetRequiredService<DatabaseMigrationStatus>().Applied.WaitAsync(TimeSpan.FromSeconds(60));

    /// <summary>A client whose requests carry a valid token for <paramref name="actor"/>.</summary>
    public HttpClient ClientFor(TestActor actor) => ClientFor(TestIdentity.TokenFor(actor));

    /// <summary>A client whose requests carry <paramref name="token"/> as their bearer token.</summary>
    public HttpClient ClientFor(string token) => CreateClient(c => c.Authenticate(token));
}
