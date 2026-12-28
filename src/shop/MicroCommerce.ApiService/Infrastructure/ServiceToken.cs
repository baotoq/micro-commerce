using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Options;

namespace MicroCommerce.ApiService.Infrastructure;

/// <summary>How other services of the shop call this one with gRPC.</summary>
public sealed class ServiceTokenOptions : AuthenticationSchemeOptions
{
    public const string Section = "Grpc";

    /// <summary>What a service proves itself with. Without one, a random token that nobody knows keeps the calls closed (Principle IV).</summary>
    public string Token { get; set; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
}

/// <summary>Checks "authorization: Bearer {token}". It says nothing about an Account.</summary>
public sealed class ServiceTokenHandler(IOptionsMonitor<ServiceTokenOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<ServiceTokenOptions>(options, logger, encoder)
{
    public const string SchemeName = "Service";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        // Compared in constant time, so that the time it takes says nothing about how much of it is right.
        var expected = Encoding.UTF8.GetBytes($"Bearer {Options.Token}");
        var isRight = CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Request.Headers.Authorization.ToString()), expected);
        return Task.FromResult(isRight
            ? AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(SchemeName)), SchemeName))
            : AuthenticateResult.Fail("Not a service of the shop."));
    }
}

public static class ServiceToken
{
    /// <summary>Lets only services of the shop call what <see cref="MapForServices{T}"/> maps.</summary>
    public static void AddCallsFromServices(this WebApplicationBuilder builder)
    {
        builder.Services.AddGrpc();
        builder.Services.AddAuthentication().AddScheme<ServiceTokenOptions, ServiceTokenHandler>(ServiceTokenHandler.SchemeName, null);
        builder.Services.AddOptions<ServiceTokenOptions>(ServiceTokenHandler.SchemeName).BindConfiguration(ServiceTokenOptions.Section);
        builder.Services.AddAuthorizationBuilder()
            .AddPolicy(ServiceTokenHandler.SchemeName, p => p.AddAuthenticationSchemes(ServiceTokenHandler.SchemeName).RequireAuthenticatedUser());

        // Without TLS a port can't tell HTTP/1.1 from HTTP/2, which gRPC needs. So gRPC has a port of its own.
        if (builder.Configuration.GetValue<int?>($"{ServiceTokenOptions.Section}:Port") is { } port)
        {
            builder.WebHost.ConfigureKestrel(k => k.ConfigureEndpointDefaults(e =>
            {
                if (e.IPEndPoint?.Port == port) e.Protocols = HttpProtocols.Http2;
            }));
        }
    }

    public static void MapForServices<T>(this WebApplication app) where T : class =>
        app.MapGrpcService<T>().RequireAuthorization(ServiceTokenHandler.SchemeName);
}
