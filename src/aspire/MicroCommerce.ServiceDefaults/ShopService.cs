using System.Text.Json;
using FastEndpoints;
using FastEndpoints.OpenApi;
using MicroCommerce.ServiceDefaults.Calls;
using MicroCommerce.ServiceDefaults.Data;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;

namespace MicroCommerce.ServiceDefaults;

/// <summary>
/// What every C# service of the shop needs around its own work (a microservice chassis): a database, sign-in, HTTP, gRPC, telemetry and
/// health. It knows nothing of the shop: no rule, no contract and no name of a service.
/// </summary>
public static class ShopService
{
    /// <summary>The connection string of the service's own database.</summary>
    public const string Database = "database";

    public static void AddShopService<TContext>(this WebApplicationBuilder builder) where TContext : DbContext
    {
        builder.AddServiceDefaults();
        builder.AddNpgsqlDbContext<TContext>(Database);

        // Development brings the schema up to date itself, retrying until PostgreSQL is reachable.
        // So does the local cluster (031), where several copies may do it at once.
        if (builder.Configuration.GetValue("Database:MigrateOnStartup", builder.Environment.IsDevelopment()))
        {
            builder.Services.AddSingleton<DatabaseMigrationStatus>();
            builder.Services.AddHostedService<DatabaseMigrator<TContext>>();
            builder.Services.AddHealthChecks().AddCheck<DatabaseMigrationHealthCheck>("database-migrations");
        }

        builder.Services.AddProblemDetails();
        builder.Services.AddExceptionHandler<DomainRuleViolationHandler>();
        builder.Services.AddSingleton(TimeProvider.System);

        // Keycloak access tokens. Authority, audience and RequireHttpsMetadata are bound from
        // Authentication:Schemes:Bearer (the AppHost sets the Authority to the dev realm).
        // JwtBearer stays the default scheme: other services have one of their own.
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(o =>
            {
                o.MapInboundClaims = false;
                o.TokenValidationParameters.NameClaimType = "name";
                o.TokenValidationParameters.RoleClaimType = "roles";
            });
        builder.Services.AddAuthorizationBuilder()
            .AddPolicy(AuthPolicies.Admin, p => p.RequireRole(AuthPolicies.AdminRole));
        builder.AddCallsFromServices();

        builder.Services.AddFastEndpoints().OpenApiDocument(o => o.DocumentName = "v1");
    }

    /// <summary>Maps everything but the gRPC calls, which each service maps with <see cref="ServiceToken.MapForServices{T}"/>.</summary>
    public static void UseShopService(this WebApplication app)
    {
        app.UseExceptionHandler();

        app.UseAuthentication();
        app.UseAuthorization();
        app.UseFastEndpoints(c =>
        {
            c.Endpoints.RoutePrefix = "api";
            c.Errors.UseProblemDetails();
            // RFC 9457 validation problems with one entry per field, e.g. errors.quantity.
            c.Errors.ProducesMetadataType = typeof(HttpValidationProblemDetails);
            c.Errors.ResponseBuilder = (failures, _, statusCode) => new HttpValidationProblemDetails(
                failures
                    .GroupBy(f => string.Join('.', f.PropertyName.Split('.').Select(JsonNamingPolicy.CamelCase.ConvertName)))
                    .ToDictionary(g => g.Key, g => g.Select(f => f.ErrorMessage).ToArray()))
            {
                Status = statusCode,
                Title = "One or more validation errors occurred.",
            };
        });

        if (app.Environment.IsDevelopment())
        {
            app.MapOpenApi();
            app.MapScalarApiReference(o => o.AddDocument("v1"));
        }

        app.MapDefaultEndpoints();
    }
}
