using Grpc.Core;
using Grpc.Core.Interceptors;
using Grpc.Net.Client;
using MicroCommerce.ServiceDefaults.Data;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Testcontainers.PostgreSql;

namespace MicroCommerce.Testing;

/// <summary>
/// Runs a service in process against a real PostgreSQL container, in the Development environment so
/// the OpenAPI document is served. FastEndpoints caches one app per fixture type, so the container
/// starts once per test run, and Testcontainers removes it afterwards.
/// JWT validation trusts <see cref="TestIdentity.SigningKey"/> instead of Keycloak; everything after
/// token validation runs for real.
/// </summary>
public abstract class ServiceFixture<TProgram> : AppFixture<TProgram> where TProgram : class
{
    private PostgreSqlContainer _postgres = null!;

    protected override async ValueTask PreSetupAsync()
    {
        _postgres = new PostgreSqlBuilder("postgres:18-alpine").Build();
        await _postgres.StartAsync();
    }

    protected override void ConfigureApp(IWebHostBuilder a)
    {
        a.UseEnvironment("Development");
        a.UseSetting("ConnectionStrings:database", _postgres.GetConnectionString());
        a.UseSetting("Grpc:Token", TestIdentity.ServiceToken);
    }

    protected override void ConfigureServices(IServiceCollection s) =>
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

    // The service migrates itself on startup in Development; wait for it rather than racing it.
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
            headers.Add("Authorization", $"Bearer {token ?? TestIdentity.ServiceToken}");
            return headers;
        });
    }
}
