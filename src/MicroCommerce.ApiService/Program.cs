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
using MicroCommerce.ApiService.Features.SimulatedProvider;
using MicroCommerce.ApiService.Infrastructure;
using MicroCommerce.ApiService.Infrastructure.Data;
using MicroCommerce.ApiService.Infrastructure.Messaging;
using MicroCommerce.ApiService.Infrastructure.OpenApi;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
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

// Product images in Azure Blob Storage, Azurite locally.
builder.AddAzureBlobServiceClient("blobs");
builder.Services.AddSingleton<MicroCommerce.ApiService.Features.Catalog.ProductImages.IProductImageStore,
    MicroCommerce.ApiService.Features.Catalog.ProductImages.BlobProductImageStore>();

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
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters.NameClaimType = "name";
        o.TokenValidationParameters.RoleClaimType = "roles";
    });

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

builder.Services.AddOptions<PaymentsOptions>().BindConfiguration(PaymentsOptions.Section).PostConfigure(o =>
{
    if (o.ConfirmationKey.Length == 0) o.ConfirmationKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
});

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
    .AddScopedActivities<RefundActivities>()
    .AddScopedActivities<DeliverOrderActivities>()
    .AddWorkflow<OrderWorkflow>()
    .AddWorkflow<RefundWorkflow>()
    .AddWorkflow<DeliverOrderWorkflow>();

// Development, tests and the local cluster (031) pay with a simulated provider. Everywhere else its routes and
// its worker don't exist, and nothing can be paid until a real one is chosen.
var simulatedProvider = builder.Configuration.GetValue($"{SimulatedProviderOptions.Section}:Enabled", builder.Environment.IsDevelopment());
if (simulatedProvider)
{
    builder.Services.AddOptions<SimulatedProviderOptions>().BindConfiguration(SimulatedProviderOptions.Section);
    builder.Services.AddHttpClient(SimulatedProviderActivities.HttpClientName);
    builder.Services.AddScoped<IPaymentProvider, SimulatedPaymentProvider>();
    builder.Services.AddHostedTemporalWorker(SimulatedPaymentProvider.TaskQueue)
        .AddScopedActivities<SimulatedProviderActivities>()
        .AddWorkflow<SimulatedPaymentWorkflow>()
        .AddWorkflow<SimulatedRefundWorkflow>();
}
else
{
    builder.Services.AddScoped<IPaymentProvider, NoPaymentProvider>();
}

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
    c.Endpoints.Filter = ep => simulatedProvider || ep.EndpointTags?.Contains(SimulatedProviderGroup.Tag) is not true;
    c.Errors.UseProblemDetails();
    // RFC 9457 validation problems with one entry per field, e.g. errors.delaySeconds.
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
