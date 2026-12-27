using CommunityToolkit.Aspire.Hosting.Dapr;
using Microsoft.Extensions.Configuration;
using MicroCommerce.AppHost;

var builder = DistributedApplication.CreateBuilder(args);

// Integration tests pass --EphemeralResources=true to get throwaway containers
// instead of reusing the persistent dev containers and their data volumes.
var ephemeral = builder.Configuration.GetValue<bool>("EphemeralResources");

// `aspire publish` and `aspire deploy` turn this same model into a Helm chart (031). Kubernetes-only
// settings live in KubernetesDeployment.cs.
var publishing = builder.ExecutionContext.IsPublishMode;

// Ephemeral runs get random ports unless they also pass --FixedPorts=true:
// the browser sign-in needs Keycloak on 8080 and the web app on 5173 (see the realm file).
var fixedPorts = builder.Configuration.GetValue("FixedPorts", !ephemeral);

// --WebPort pins only the web app's port. The browser e2e suite passes 5174, the realm's second
// redirect URI, so it can run next to a dev Marketplace on 5173 and 8080; Keycloak keeps a random port.
var webPort = builder.Configuration.GetValue<int?>("WebPort");

// Generated once and kept in user secrets; shown in the dashboard's Parameters view. Never committed.
var buyerPassword = AddSecret("dev-buyer-password");
var operatorPassword = AddSecret("dev-operator-password");
var merchantPassword = AddSecret("dev-merchant-password");
var daprAppApiToken = AddSecret("dapr-app-api-token");
var paymentConfirmationKey = AddSecret("payment-confirmation-key");
// Lets the notification service (019) look up an Account's verified email address in Keycloak. The cluster needs it
// too, although the service doesn't run there yet: without a value the realm's client would get a secret anyone can read.
var notificationsClientSecret = AddSecret("notifications-client-secret");

var postgres = builder.AddPostgres("postgres");
// Plain TCP: the Dapr pub/sub component below doesn't enable TLS, and Redis is only reached locally.
#pragma warning disable ASPIRECERTIFICATES001 // WithoutHttpsCertificate is experimental
var redis = builder.AddRedis("redis").WithoutHttpsCertificate();
#pragma warning restore ASPIRECERTIFICATES001
var temporal = builder.AddContainer("temporal", "temporalio/temporal", "1.11.0")
    .WithArgs("server", "start-dev", "--ip", "0.0.0.0")
    .WithEndpoint(targetPort: 7233, name: "grpc")
    .WithHttpEndpoint(targetPort: 8233, name: "ui");

// The dev realm (clients, Platform Operator role, seeded Accounts) is imported when Keycloak doesn't
// have it yet. Its passwords are ${MC_*} placeholders that Keycloak fills from the environment.
// The persistent volume keeps an imported realm, so delete the volume after editing the realm file.
// The stable port keeps the token issuer, and so the browser's OIDC session, the same across runs.
var keycloak = builder.AddKeycloak("keycloak", port: fixedPorts ? 8080 : null)
    .WithEnvironment("MC_BUYER_PASSWORD", buyerPassword)
    .WithEnvironment("MC_OPERATOR_PASSWORD", operatorPassword)
    .WithEnvironment("MC_MERCHANT_PASSWORD", merchantPassword)
    .WithEnvironment("MC_NOTIFICATIONS_CLIENT_SECRET", notificationsClientSecret);
if (!publishing) keycloak.WithRealmImport("../../deploy/k8s/infra/keycloak/realms"); // A bind mount; the cluster gets a ConfigMap.
var keycloakIssuer = ReferenceExpression.Create($"{keycloak.GetEndpoint("http")}/realms/micro-commerce");

if (!ephemeral)
{
    // The cluster's persistent volumes are matched by name; local volumes keep their generated names.
    postgres.WithDataVolume(publishing ? "postgres-data" : null).WithLifetime(ContainerLifetime.Persistent);
    redis.WithDataVolume(publishing ? "redis-data" : null).WithLifetime(ContainerLifetime.Persistent);
    keycloak.WithDataVolume(publishing ? "keycloak-data" : null).WithLifetime(ContainerLifetime.Persistent);
    temporal.WithArgs("--db-filename", "/temporal-data/temporal.db")
        .WithVolume("temporal-data", "/temporal-data").WithLifetime(ContainerLifetime.Persistent);
}

var db = postgres.AddDatabase("micro-commerce-db");

// Product images (constitution 1.1.0): Azure Blob Storage, run locally as the Azurite emulator.
// Persistent like the other resources, unless this is an ephemeral (test) run.
IResourceBuilder<IResourceWithConnectionString> blobs = publishing
    ? builder.AddClusterStorage("storage", "blobs")
    : builder.AddAzureStorage("storage").RunAsEmulator(emulator =>
    {
        // Newer than Aspire's default: an older Azurite rejects the Blob SDK's API version.
        emulator.WithImageTag("3.38.0");
        if (!ephemeral)
        {
            emulator.WithDataVolume().WithLifetime(ContainerLifetime.Persistent);
        }
    }).AddBlobs("blobs");

var api = builder.AddDotnetProject("apiservice", "../MicroCommerce.ApiService/MicroCommerce.ApiService.csproj")
    .WithEnvironment("APP_API_TOKEN", daprAppApiToken)
    .WithExternalHttpEndpoints()
    // Over plain HTTP, so the check doesn't depend on the machine trusting the ASP.NET dev certificate.
    .WithHttpHealthCheck("/health", endpointName: "http")
    .WithReference(db)
    .WaitFor(db)
    .WithReference(blobs)
    .WaitFor(blobs)
    .WaitFor(redis)
    .WithEnvironment("Temporal__Address", temporal.GetEndpoint("grpc").Property(EndpointProperty.HostAndPort))
    .WithEnvironment("Temporal__Namespace", "default")
    .WaitFor(temporal)
    .WithEnvironment("Authentication__Schemes__Bearer__Authority", keycloakIssuer)
    .WaitFor(keycloak);

// Payment (009): the key that signs the payment provider's confirmations. The simulated provider runs inside
// the API and sends them to it over HTTP, as a real one would.
api.WithEnvironment("Payments__ConfirmationKey", paymentConfirmationKey)
    .WithEnvironment("SimulatedProvider__ConfirmationUrl", api.GetEndpoint("http"));

// The Traffic Overview's figures (constitution 1.6.0). ClickHouse subscribes to PostgreSQL itself, with the
// address and credentials below; the API tells it which tables (TrafficReplication). Local runs only: the
// bind mounts can't be published, and without ClickHouse only the Traffic Overview is unavailable.
if (!publishing)
{
    // Logical replication feeds ClickHouse (030 research R1). The limit keeps a ClickHouse that is gone for
    // long from filling the disk with WAL: it loses its replication slot instead (R2).
    postgres.WithArgs("-c", "wal_level=logical", "-c", "max_slot_wal_keep_size=1GB");

    var clickhousePassword = AddSecret("clickhouse-password");
    var postgresEndpoint = postgres.GetEndpoint("tcp");
    var clickhouse = builder.AddContainer("clickhouse", "clickhouse/clickhouse-server", "26.12.8.12")
        .WithHttpEndpoint(targetPort: 8123, name: "http")
        .WithHttpHealthCheck("/ping")
        .WithBindMount("./ClickHouse/marketplace-postgres.xml", "/etc/clickhouse-server/config.d/marketplace-postgres.xml", isReadOnly: true)
        .WithBindMount("./ClickHouse/traffic-user.xml", "/etc/clickhouse-server/users.d/traffic-user.xml", isReadOnly: true)
        .WithEnvironment("CLICKHOUSE_USER", "traffic")
        .WithEnvironment("CLICKHOUSE_PASSWORD", clickhousePassword)
        .WithEnvironment("MC_POSTGRES_HOST", postgresEndpoint.Property(EndpointProperty.Host))
        .WithEnvironment("MC_POSTGRES_PORT", postgresEndpoint.Property(EndpointProperty.Port))
        .WithEnvironment("MC_POSTGRES_DATABASE", db.Resource.DatabaseName)
        .WithEnvironment("MC_POSTGRES_USER", "postgres")
        .WithEnvironment("MC_POSTGRES_PASSWORD", postgres.Resource.PasswordParameter);
    if (!ephemeral)
    {
        clickhouse.WithVolume("clickhouse-data", "/var/lib/clickhouse").WithLifetime(ContainerLifetime.Persistent);
    }

    // No WaitFor: the API starts without ClickHouse and keeps trying to reach it.
    var clickhouseHttp = clickhouse.GetEndpoint("http");
    api.WithEnvironment("ConnectionStrings__clickhouse", ReferenceExpression.Create(
        $"Host={clickhouseHttp.Property(EndpointProperty.Host)};Port={clickhouseHttp.Property(EndpointProperty.Port)};Username=traffic;Password={clickhousePassword};Timeout=5"));
}

var web = builder.AddViteApp("web", "../MicroCommerce.Web")
    .WithPnpm()
    .WithReference(api)
    .WithEnvironment("VITE_OIDC_AUTHORITY", keycloakIssuer)
    .WithEnvironment("VITE_OIDC_CLIENT_ID", "micro-commerce-web")
    .WithExternalHttpEndpoints()
    // Healthy only once Vite serves the page, not as soon as its process starts.
    .WithHttpHealthCheck("/")
    .WaitFor(api)
    .WaitFor(keycloak);

if (!publishing)
{
    // The browser's telemetry goes through Vite's proxy to the dashboard (035). Browsers can't speak gRPC. Test
    // runs have no dashboard, and so no browser telemetry.
    web.WithOtlpExporterIfEndpointAvailable(OtlpProtocol.HttpProtobuf);
}

if (ephemeral)
{
    // Vite allows one dev server per project. Test runs start next to each other and next to a dev Marketplace.
    web.WithArgs("--bypass-lock");
}

// The realm registers http://localhost:5173 (development) and http://localhost:5174 (e2e suite)
// as the web app's redirect URIs.
if (webPort is { } port)
{
    // Not proxied: Aspire's testing builder randomizes the host port of proxied endpoints, and the
    // realm only accepts this exact port. Vite listens on it directly (PORT, strictPort).
    web.WithEndpoint("http", e =>
    {
        e.Port = port;
        e.TargetPort = port;
        e.IsProxied = false;
    });
}
else if (fixedPorts)
{
    web.WithEndpoint("http", e => e.Port = 5173);
}

if (publishing)
{
    builder.AddMarketplaceKubernetes(api, web, postgres, redis, temporal, keycloak, db.Resource.DatabaseName);
}
else
{
    // Registers the lifecycle hook that starts each sidecar with the Dapr CLI (`dapr init --slim`).
    builder.AddDapr();

    // Dapr pub/sub on Aspire's own Redis, which requires a password (research R6, spike T011(b)).
    // AddDaprPubSub would generate an in-memory component and drop the metadata, so the component
    // type is named explicitly. Both values reach daprd through the toolkit's environment secret store,
    // never through a file.
    var redisEndpoint = redis.GetEndpoint("tcp");
    var pubsub = builder.AddDaprComponent("pubsub", "pubsub.redis")
        .WithMetadata("redisHost", ReferenceExpression.Create($"{redisEndpoint.Property(EndpointProperty.Host)}:{redisEndpoint.Property(EndpointProperty.Port)}"))
        .WithMetadata("redisPassword", redis.Resource.PasswordParameter!);

    api.WithDaprSidecar(sidecar => AddPubSub(sidecar, "apiservice"));

    // The notification service (019), written in Go with Kratos. The API doesn't know it: it listens to the API's events and
    // keeps its Notifications in a schema of its own. Local runs only until the cluster has an image of it.
    // Mailpit catches its emails and shows them on its own page, so none reaches a real mailbox.
    var mailpit = builder.AddContainer("mailpit", "axllent/mailpit", "v1.35.1")
        .WithHttpEndpoint(targetPort: 8025, name: "http")
        .WithEndpoint(targetPort: 1025, name: "smtp")
        .WithHttpHealthCheck("/readyz");
    if (!ephemeral) mailpit.WithLifetime(ContainerLifetime.Persistent);
    var smtp = mailpit.GetEndpoint("smtp");

    var notifications = builder.AddGoApp("notifications", "../MicroCommerce.Notifications", packagePath: "./cmd/server")
        .WithHttpEndpoint(env: "PORT")
        .WithOtlpExporterIfEndpointAvailable(OtlpProtocol.Grpc)
        .WithHttpHealthCheck("/health")
        .WithEnvironment("APP_API_TOKEN", daprAppApiToken)
        .WithEnvironment("DATABASE_URL", db.Resource.UriExpression)
        .WithEnvironment("TEMPORAL_ADDRESS", temporal.GetEndpoint("grpc").Property(EndpointProperty.HostAndPort))
        .WithEnvironment("TEMPORAL_NAMESPACE", "default")
        .WithEnvironment("OIDC_AUTHORITY", keycloakIssuer)
        .WithEnvironment("OIDC_AUDIENCE", "micro-commerce-api")
        .WithEnvironment("KEYCLOAK_CLIENT_ID", "micro-commerce-notifications")
        .WithEnvironment("KEYCLOAK_CLIENT_SECRET", notificationsClientSecret)
        .WithEnvironment("SMTP_HOST", smtp.Property(EndpointProperty.Host))
        .WithEnvironment("SMTP_PORT", smtp.Property(EndpointProperty.Port))
        .WithEnvironment("MAIL_FROM", "no-reply@micro-commerce.test")
        .WithEnvironment("WEB_URL", web.GetEndpoint("http"))
        .WaitFor(db)
        .WaitFor(redis)
        .WaitFor(temporal)
        .WaitFor(keycloak)
        .WithDaprSidecar(sidecar => AddPubSub(sidecar, "notifications"));

    // No WaitFor: without the service, only the bell and the emails are missing.
    web.WithReference(notifications.GetEndpoint("http"));

    void AddPubSub(IResourceBuilder<IDaprSidecarResource> sidecar, string appId) => sidecar
        // Only pub/sub is used. With the addresses left at their defaults, daprd waits for a placement and a
        // scheduler service that `dapr init --slim` doesn't start, and never reports healthy.
        .WithOptions(new DaprSidecarOptions { AppId = appId, PlacementHostAddress = "", SchedulerHostAddress = "" })
        // The sidecar resource has no WithEnvironment; the toolkit copies environment callbacks
        // from it onto the daprd process. daprd then sends the token as the dapr-api-token header.
        .WithAnnotation(new EnvironmentCallbackAnnotation(c => c.EnvironmentVariables["APP_API_TOKEN"] = daprAppApiToken.Resource))
        .WithReference(pubsub);
}

builder.Build().Run();

IResourceBuilder<ParameterResource> AddSecret(string name) =>
    builder.AddParameter(name, new GenerateParameterDefault { MinLength = 24, Special = false }, secret: true, persist: true);
