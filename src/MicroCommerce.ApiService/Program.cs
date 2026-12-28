using System.Security.Cryptography;
using System.Text.Json;
using FastEndpoints;
using FastEndpoints.OpenApi;
using MicroCommerce.ApiService.Features.Accounts;
using MicroCommerce.ApiService.Features.Buying;
using MicroCommerce.ApiService.Features.Buying.Data;
using MicroCommerce.ApiService.Features.Buying.Payments;
using MicroCommerce.ApiService.Features.Catalog;
using MicroCommerce.ApiService.Features.Catalog.Data;
using MicroCommerce.ApiService.Infrastructure;
using MicroCommerce.ApiService.Infrastructure.Data;
using MicroCommerce.ApiService.Infrastructure.Messaging;
using MicroCommerce.ApiService.Infrastructure.OpenApi;
using MicroCommerce.Contracts.Payment.V1;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Scalar.AspNetCore;
using Temporalio.Extensions.Hosting;
using Temporalio.Extensions.OpenTelemetry;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
// What the service defaults don't know about: workflows and the shop's own figures.
builder.Services.AddOpenTelemetry()
    .WithTracing(t => t.AddSource(
        TracingInterceptor.ClientSource.Name,
        TracingInterceptor.WorkflowsSource.Name,
        TracingInterceptor.ActivitiesSource.Name))
    .WithMetrics(m => m.AddMeter(BuyingMetrics.MeterName));

// One database, one schema per area.
builder.AddNpgsqlDbContext<CatalogDbContext>("micro-commerce-db",
    configureDbContextOptions: o => o.UseNpgsql(CatalogDbContext.ConfigureNpgsql));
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
builder.Services.AddSingleton(TimeProvider.System);

// Keycloak access tokens. Authority, audience and RequireHttpsMetadata are bound from
// Authentication:Schemes:Bearer (the AppHost sets the Authority to the dev realm).
// JwtBearer stays the default scheme: the Dapr scheme is only for the sidecar's /dapr/* calls.
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters.NameClaimType = "name";
        o.TokenValidationParameters.RoleClaimType = "roles";
    })
    // Checks the dapr-api-token header against APP_API_TOKEN, which the AppHost generates. Without one,
    // a random token nobody knows keeps /dapr/* closed instead of open (Principle IV).
    .AddDapr(o => o.Token = builder.Configuration["APP_API_TOKEN"] is { Length: > 0 } token
        ? token
        : Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));

builder.Services.AddAuthorizationBuilder()
    .AddPolicy(AuthPolicies.Admin, p => p.RequireRole(AuthPolicies.AdminRole));
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentAccount, HttpCurrentAccount>();
builder.Services.AddScoped<MicroCommerce.ApiService.Features.Catalog.AdminProducts.AdminCatalog>();
builder.Services.AddScoped<MicroCommerce.ApiService.Features.Catalog.Storefront.IProductSearch, MicroCommerce.ApiService.Features.Catalog.Storefront.PostgresProductSearch>();

// What Catalog publishes to other areas, and the Buying area.
builder.Services.AddScoped<ICatalogLookup, CatalogLookup>();
builder.Services.AddScoped<IStockReservations, StockReservations>();
builder.Services.AddScoped<BuyerCart>();
builder.Services.AddScoped<StockHold>();
builder.Services.AddSingleton<BuyingMetrics>();
builder.Services.AddOptions<BuyingOptions>().BindConfiguration(BuyingOptions.Section)
    .Validate(o => o.IsValid, "Buying: PaymentWindow and ShippingFee must be above 0, and ReservationGrace 0 or more.")
    .ValidateOnStart();

// Payment is a service of its own (043). gRPC sends the token over plain HTTP too, as it stays inside the cluster.
builder.Services.AddOptions<PaymentOptions>().BindConfiguration(PaymentOptions.Section);
builder.Services.AddGrpcClient<PaymentService.PaymentServiceClient>((sp, o) => o.Address = new Uri(sp.GetRequiredService<IOptions<PaymentOptions>>().Value.Address))
    .ConfigureChannel(o => o.UnsafeUseInsecureChannelCallCredentials = true)
    .AddCallCredentials((_, metadata, sp) =>
    {
        metadata.Add("Authorization", $"Bearer {sp.GetRequiredService<IOptions<PaymentOptions>>().Value.Token}");
        return Task.CompletedTask;
    });
builder.Services.AddScoped<IPaymentClient, GrpcPaymentClient>();

// Messaging through the Dapr sidecar.
builder.Services.AddDaprClient();
builder.Services.AddSingleton<IIntegrationEventPublisher, DaprIntegrationEventPublisher>();

// Durable workflows: a hosted Temporal worker inside the API.
builder.Services.AddTemporalClient(options =>
{
    options.TargetHost = builder.Configuration["Temporal:Address"] ?? "localhost:7233";
    options.Namespace = builder.Configuration["Temporal:Namespace"] ?? "default";
    // The workers take it over from the client. It carries the trace from a request into the workflow it starts.
    options.Interceptors = [new TracingInterceptor()];
});
builder.Services.AddHostedTemporalWorker(OrderWorkflow.TaskQueue)
    .AddScopedActivities<OrderActivities>()
    .AddScopedActivities<DeliverOrderActivities>()
    .AddWorkflow<OrderWorkflow>()
    .AddWorkflow<DeliverOrderWorkflow>();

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

app.MapDefaultEndpoints();

await app.RunAsync();

public partial class Program;
