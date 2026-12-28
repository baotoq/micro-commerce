using System.Security.Cryptography;
using Grpc.Core;
using Grpc.Core.Interceptors;
using Grpc.Net.Client;
using MicroCommerce.ApiService.Features.Buying.Catalog;
using MicroCommerce.ApiService.Infrastructure.Data;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Testcontainers.PostgreSql;

namespace MicroCommerce.FunctionalTests;

/// <summary>
/// Runs the API in process against a real PostgreSQL container, in the Development environment so
/// the OpenAPI document is served. FastEndpoints caches one app per fixture type, so the container
/// starts once per test run, and Testcontainers removes it afterwards.
/// JWT validation trusts <see cref="TestIdentity.SigningKey"/> instead of Keycloak; everything after
/// token validation runs for real.
/// </summary>
public class ApiFixture : AppFixture<Program>
{
    private PostgreSqlContainer _postgres = null!;

    // Static, like the rest below: FastEndpoints makes a fixture instance per test class but caches one app.
    /// <summary>What other services of the shop prove themselves with; random per test run.</summary>
    public static string ServiceToken { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    /// <summary>Stands in for the Catalog service.</summary>
    public static FakeCatalog Catalog { get; } = new();

    private static readonly CapturedLogs SharedLogs = new();

    /// <summary>The app's warning-and-above log entries; shared like the app.</summary>
    public CapturedLogs Logs => SharedLogs;

    protected override async ValueTask PreSetupAsync()
    {
        _postgres = new PostgreSqlBuilder("postgres:18-alpine").Build();
        await _postgres.StartAsync();
    }

    protected override void ConfigureApp(IWebHostBuilder a)
    {
        a.UseEnvironment("Development");
        a.UseSetting("ConnectionStrings:micro-commerce-db", _postgres.GetConnectionString());
        a.UseSetting("Grpc:Token", ServiceToken);
    }

    protected override void ConfigureServices(IServiceCollection s)
    {
        s.AddSingleton<ILoggerProvider>(SharedLogs);
        s.AddSingleton<ICatalogClient>(Catalog);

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

    /// <summary>What another service of the shop calls with gRPC, with <paramref name="token"/> as its proof.</summary>
    public CallInvoker CallsFromService(string? token = null)
    {
        // The app runs in this process, so there is no address, and no TLS that gRPC wants before it sends a token.
        var channel = GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions { HttpHandler = CreateHandler() });
        return channel.Intercept(headers =>
        {
            headers.Add("Authorization", $"Bearer {token ?? ServiceToken}");
            return headers;
        });
    }
}
