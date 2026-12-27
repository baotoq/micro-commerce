using System.Security.Cryptography;
using System.Text.Json;
using ClickHouse.Driver;
using ClickHouse.Driver.Diagnostic;
using FastEndpoints;
using FastEndpoints.OpenApi;
using MicroCommerce.ApiService.Features.Accounts;
using MicroCommerce.ApiService.Features.Accounts.Data;
using MicroCommerce.ApiService.Features.Buying;
using MicroCommerce.ApiService.Features.Buying.Data;
using MicroCommerce.ApiService.Features.Buying.Payments;
using MicroCommerce.ApiService.Features.Buying.Vouchers;
using MicroCommerce.ApiService.Features.Catalog;
using MicroCommerce.ApiService.Features.Catalog.Data;
using MicroCommerce.ApiService.Features.Catalog.FlashSales;
using MicroCommerce.ApiService.Features.Catalog.Moderation;
using MicroCommerce.ApiService.Features.Diagnostics;
using MicroCommerce.ApiService.Features.SimulatedProvider;
using MicroCommerce.ApiService.Features.Traffic;
using MicroCommerce.ApiService.Features.Traffic.Data;
using MicroCommerce.ApiService.Infrastructure;
using MicroCommerce.ApiService.Infrastructure.Data;
using MicroCommerce.ApiService.Infrastructure.Messaging;
using MicroCommerce.ApiService.Infrastructure.OpenApi;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;
using Temporalio.Extensions.Hosting;
using Temporalio.Extensions.OpenTelemetry;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
// What the service defaults don't know about (035): workflows, ClickHouse and the Marketplace's own figures.
builder.Services.AddOpenTelemetry()
    .WithTracing(t => t.AddSource(
        TracingInterceptor.ClientSource.Name,
        TracingInterceptor.WorkflowsSource.Name,
        TracingInterceptor.ActivitiesSource.Name,
        ClickHouseDiagnosticsOptions.ActivitySourceName))
    .WithMetrics(m => m.AddMeter(BuyingMetrics.MeterName));

builder.AddNpgsqlDbContext<AppDbContext>("micro-commerce-db");
// One database, one schema per area (002 research R2).
builder.AddNpgsqlDbContext<AccountsDbContext>("micro-commerce-db",
    configureDbContextOptions: o => o.UseNpgsql(AccountsDbContext.ConfigureNpgsql));
builder.AddNpgsqlDbContext<CatalogDbContext>("micro-commerce-db",
    configureDbContextOptions: o => o.UseNpgsql(CatalogDbContext.ConfigureNpgsql));
builder.AddNpgsqlDbContext<BuyingDbContext>("micro-commerce-db",
    configureDbContextOptions: o => o.UseNpgsql(BuyingDbContext.ConfigureNpgsql));
builder.AddNpgsqlDbContext<TrafficDbContext>("micro-commerce-db",
    configureDbContextOptions: o => o.UseNpgsql(TrafficDbContext.ConfigureNpgsql));

// ClickHouse's copy of the Traffic tables (constitution 1.6.0). Optional and not a health check: without it,
// only the Traffic Overview is unavailable (030 research R5). The local cluster (031) has none.
var clickHouse = builder.Configuration.GetConnectionString("clickhouse");
if (clickHouse is not null) builder.Services.AddSingleton<IClickHouseClient>(_ => new ClickHouseClient(clickHouse));
builder.Services.AddSingleton<TrafficReport>();

// Product images in Azure Blob Storage, Azurite locally (constitution 1.1.0, research R7).
builder.AddAzureBlobServiceClient("blobs");
builder.Services.AddSingleton<MicroCommerce.ApiService.Features.Catalog.ProductImages.IProductImageStore,
    MicroCommerce.ApiService.Features.Catalog.ProductImages.BlobProductImageStore>();

// Development brings the schema up to date itself, retrying until PostgreSQL is reachable (FR-004).
// So does the local cluster (031), where several copies may do it at once.
if (builder.Configuration.GetValue("Database:MigrateOnStartup", builder.Environment.IsDevelopment()))
{
    builder.Services.AddSingleton<DatabaseMigrationStatus>();
    builder.Services.AddHostedService<DatabaseMigrator>();
    if (clickHouse is not null) builder.Services.AddHostedService<TrafficReplication>();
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
    .AddPolicy(AuthPolicies.PlatformOperator, p => p.RequireRole(AuthPolicies.PlatformOperatorRole));
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentAccount, HttpCurrentAccount>();
builder.Services.AddScoped<IMerchantDirectory, EfMerchantDirectory>();
builder.Services.AddScoped<IProductDirectory, EfProductDirectory>();
builder.Services.AddScoped<CurrentMerchant>();
builder.Services.AddScoped<ICurrentMerchant>(sp => sp.GetRequiredService<CurrentMerchant>());
builder.Services.AddScoped<MicroCommerce.ApiService.Features.Catalog.MerchantProducts.MerchantCatalog>();
builder.Services.AddScoped<MicroCommerce.ApiService.Features.Catalog.Marketplace.IProductSearch, MicroCommerce.ApiService.Features.Catalog.Marketplace.PostgresProductSearch>();

// What Catalog publishes to other areas (008 plan R1), and the Buying area.
builder.Services.AddScoped<ICatalogLookup, CatalogLookup>();
builder.Services.AddScoped<IStockReservations, StockReservations>();
builder.Services.AddSingleton<LiveOffers>();
builder.Services.AddScoped<BuyerCart>();
builder.Services.AddSingleton<BuyingMetrics>();
builder.Services.AddScoped<VoucherDesk>();
builder.Services.AddScoped<MerchantVouchers>();
builder.Services.AddOptions<BuyingOptions>().BindConfiguration(BuyingOptions.Section)
    .Validate(o => o.IsValid, "Buying: PaymentWindow and ShippingFee must be above 0, and ReservationGrace 0 or more.")
    .ValidateOnStart();

builder.Services.AddOptions<PaymentsOptions>().BindConfiguration(PaymentsOptions.Section).PostConfigure(o =>
{
    if (o.ConfirmationKey.Length == 0) o.ConfirmationKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
});

// Messaging through the Dapr sidecar (research R6).
builder.Services.AddDaprClient();
builder.Services.AddSingleton<IIntegrationEventPublisher, DaprIntegrationEventPublisher>();
builder.Services.AddScoped<IInbox, Inbox>();

// Durable workflows: a hosted Temporal worker inside the API (research R5).
builder.Services.AddTemporalClient(options =>
{
    options.TargetHost = builder.Configuration["Temporal:Address"] ?? "localhost:7233";
    options.Namespace = builder.Configuration["Temporal:Namespace"] ?? "default";
    // The workers take it over from the client. It carries the trace from a request into the workflow it starts.
    options.Interceptors = [new TracingInterceptor()];
});
builder.Services.AddHostedTemporalWorker(SampleProcessWorkflow.TaskQueue)
    .AddScopedActivities<SampleProcessActivities>()
    .AddWorkflow<SampleProcessWorkflow>();
builder.Services.AddHostedTemporalWorker(CheckoutWorkflow.TaskQueue)
    .AddScopedActivities<CheckoutActivities>()
    .AddScopedActivities<RefundActivities>()
    .AddWorkflow<CheckoutWorkflow>()
    .AddWorkflow<RefundWorkflow>();
builder.Services.AddSingleton<CatalogWorkflows>();
builder.Services.AddHostedTemporalWorker(CatalogWorkflows.TaskQueue)
    .AddScopedActivities<FlashSaleActivities>()
    .AddScopedActivities<ProductRemovedActivities>()
    .AddWorkflow<FlashSaleWorkflow>()
    .AddWorkflow<ProductRemovedWorkflow>();

// Development, tests and the local cluster (031) pay with a simulated provider. Everywhere else its routes and
// its worker don't exist, and nothing can be paid until a real one is chosen (009 FR-013).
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
    // RFC 9457 validation problems with one entry per field, e.g. errors.delaySeconds (FR-015).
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
