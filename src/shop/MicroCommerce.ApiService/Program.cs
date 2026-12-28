using System.Text.Json;
using FastEndpoints;
using FastEndpoints.OpenApi;
using MicroCommerce.ApiService.Features.Accounts;
using MicroCommerce.ApiService.Features.Buying;
using MicroCommerce.ApiService.Features.Buying.Catalog;
using MicroCommerce.ApiService.Features.Buying.Data;
using MicroCommerce.ApiService.Features.Inventory;
using MicroCommerce.ApiService.Features.Inventory.Data;
using MicroCommerce.ApiService.Infrastructure;
using MicroCommerce.ApiService.Infrastructure.Data;
using MicroCommerce.ApiService.Infrastructure.OpenApi;
using MicroCommerce.Contracts.Catalog.V1;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// One database, one schema per area.
builder.AddNpgsqlDbContext<InventoryDbContext>("micro-commerce-db",
    configureDbContextOptions: o => o.UseNpgsql(InventoryDbContext.ConfigureNpgsql));
builder.AddNpgsqlDbContext<BuyingDbContext>("micro-commerce-db",
    configureDbContextOptions: o => o.UseNpgsql(BuyingDbContext.ConfigureNpgsql));

// Development brings the schema up to date itself, retrying until PostgreSQL is reachable.
// So does the local cluster (031), where several copies may do it at once.
if (builder.Configuration.GetValue("Database:MigrateOnStartup", builder.Environment.IsDevelopment()))
{
    builder.Services.AddSingleton<DatabaseMigrationStatus>();
    builder.Services.AddHostedService<DatabaseMigrator>();
    builder.Services.AddHealthChecks().AddCheck<DatabaseMigrationHealthCheck>("database-migrations");
}

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<DomainRuleViolationHandler>();
builder.Services.AddExceptionHandler<CatalogUnavailableHandler>();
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

builder.AddCallsFromServices();
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(AuthPolicies.Admin, p => p.RequireRole(AuthPolicies.AdminRole));
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentAccount, HttpCurrentAccount>();

// What Inventory publishes to other areas, and the Buying area.
builder.Services.AddScoped<IStockLevels, StockLevels>();
builder.Services.AddScoped<IStockReservations, StockReservations>();
builder.Services.AddScoped<BuyerCart>();
builder.Services.AddOptions<BuyingOptions>().BindConfiguration(BuyingOptions.Section)
    .Validate(o => o.IsValid, "Buying: ShippingFee must be above 0.")
    .ValidateOnStart();

// Catalog (038) is a service of its own.
builder.Services.AddServiceClient<CatalogService.CatalogServiceClient>("Catalog");
builder.Services.AddScoped<ICatalogClient, GrpcCatalogClient>();

builder.Services
    .AddFastEndpoints()
    .OpenApiDocument(o =>
    {
        o.DocumentName = "v1";
        o.ConfigureOpenApi = x => x.AddSchemaTransformer<VogenIdSchemaTransformer>();
    });

var app = builder.Build();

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

// What Checkout (042) asks of Cart and Inventory.
app.MapForServices<CartCalls>();
app.MapForServices<InventoryCalls>();

app.MapDefaultEndpoints();

await app.RunAsync();

public partial class Program;
