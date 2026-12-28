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
// redirect URI, so it can run next to a dev run on 5173 and 8080; Keycloak keeps a random port.
var webPort = builder.Configuration.GetValue<int?>("WebPort");

// Where every service of ours says that it is well.
const string healthPath = "/health";
// What tells a service where its database is, and how to sign in there.
const string databaseUrl = "DATABASE_URL";

// Generated once and kept in user secrets; shown in the dashboard's Parameters view. Never committed.
var buyerPassword = AddSecret("dev-buyer-password");
var adminPassword = AddSecret("dev-admin-password");
var daprAppApiToken = AddSecret("dapr-app-api-token");
// Lets the notification service (019) look up an Account's verified email address in Keycloak.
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

// The dev realm (clients, the admin role, seeded Accounts) is imported when Keycloak doesn't
// have it yet. Its passwords are ${MC_*} placeholders that Keycloak fills from the environment.
// The persistent volume keeps an imported realm, so delete the volume after editing the realm file.
// The stable port keeps the token issuer, and so the browser's OIDC session, the same across runs.
var keycloak = builder.AddKeycloak("keycloak", port: fixedPorts ? 8080 : null)
    .WithEnvironment("MC_BUYER_PASSWORD", buyerPassword)
    .WithEnvironment("MC_ADMIN_PASSWORD", adminPassword)
    .WithEnvironment("MC_NOTIFICATIONS_CLIENT_SECRET", notificationsClientSecret);
if (!publishing) keycloak.WithRealmImport("../../../deploy/k8s/infra/keycloak/realms"); // A bind mount; the cluster gets a ConfigMap.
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

// Media's images: Azure Blob Storage, run locally as the Azurite emulator.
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

var api = builder.AddDotnetProject("apiservice", "../../shop/MicroCommerce.ApiService/MicroCommerce.ApiService.csproj")
    .WithExternalHttpEndpoints()
    // Over plain HTTP, so the check doesn't depend on the machine trusting the ASP.NET dev certificate.
    .WithHttpHealthCheck(healthPath, endpointName: "http")
    .WithReference(db)
    .WaitFor(db)
    .WithEnvironment("Authentication__Schemes__Bearer__Authority", keycloakIssuer)
    .WaitFor(keycloak);

// Not used any more. Data volumes from before ClickHouse was removed hold a logical replication slot, and
// PostgreSQL refuses to start on one without this. The limit keeps the slot from filling the disk.
if (!publishing) postgres.WithArgs("-c", "wal_level=logical", "-c", "max_slot_wal_keep_size=1GB");

var web = builder.AddViteApp("web", "../../web")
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
    // Vite allows one dev server per project. Test runs start next to each other and next to a dev run.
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

// The notification service (019), written in Go with Kratos. Nobody calls it: it listens to the other services' events and
// keeps its Notifications in a schema of its own. Mailpit catches its emails and shows them on its own page, so none
// reaches a real mailbox.
var mailpit = builder.AddContainer("mailpit", "axllent/mailpit", "v1.35.1")
    .WithHttpEndpoint(targetPort: 8025, name: "http")
    .WithEndpoint(targetPort: 1025, name: "smtp")
    .WithHttpHealthCheck("/readyz");
if (!ephemeral) mailpit.WithLifetime(ContainerLifetime.Persistent);
var smtp = mailpit.GetEndpoint("smtp");

// Published from the Dockerfile in its folder, which also needs the folder next to it: the chassis that the Go services share.
var notifications = builder.AddGoApp("notifications", "../../notifications", packagePath: "./cmd/server")
    .WithHttpEndpoint(env: "PORT", targetPort: publishing ? 8080 : null)
    .WithOtlpExporterIfEndpointAvailable(OtlpProtocol.Grpc)
    .WithHttpHealthCheck(healthPath)
    .WithEnvironment("APP_API_TOKEN", daprAppApiToken)
    .WithEnvironment(databaseUrl, db.Resource.UriExpression)
    .WithEnvironment("TEMPORAL_ADDRESS", temporal.GetEndpoint("grpc").Property(EndpointProperty.HostAndPort))
    .WithEnvironment("TEMPORAL_NAMESPACE", "default")
    .WithAccessTokensOf(keycloakIssuer)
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
    .PublishAsDockerFile(container => container.WithDockerfile("../..", "notifications/Dockerfile"));

if (publishing)
{
    builder.AddMarketplaceKubernetes(api, notifications, web, postgres, redis, temporal, keycloak, db.Resource.DatabaseName);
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

    notifications.WithDaprSidecar(sidecar => ReceiveEvents(AddPubSub(sidecar, "notifications")));

    // No WaitFor: without the service, only the bell and the emails are missing.
    web.WithReference(notifications.GetEndpoint("http"));

    // Media (039), written in Rust with axum: takes image files in and gives them out in the sizes that a page needs.
    // Aspire's own Rust integration is still a preview. The cluster gets it with its manifests.
    var media = builder.AddExecutable("media", "cargo", "../../media", "run", "--quiet")
        .WithHttpEndpoint(env: "PORT")
        .WithOtlpExporterIfEndpointAvailable(OtlpProtocol.HttpProtobuf)
        .WithHttpHealthCheck(healthPath)
        .WithEnvironment("STORAGE_CONNECTION_STRING", blobs)
        // On Linux, memory goes back to the system after each image. Otherwise every thread keeps some of it.
        .WithEnvironment("MALLOC_ARENA_MAX", "1")
        .WithAccessTokensOf(keycloakIssuer)
        .WaitFor(blobs)
        .WaitFor(keycloak);
    // No WaitFor: without the service, only the images are missing.
    web.WithReference(media.GetEndpoint("http"));

    // Catalog (038), written in Python with FastAPI. Its database and its login are its own, so it can't read another
    // service's tables and nothing else reads its own.
    const string catalogName = "catalog";
    var catalogPassword = AddSecret("catalog-db-password");
    var catalogToken = AddSecret("catalog-grpc-token");
    var catalogDb = postgres.AddDatabase("catalog-db").WithOwner(catalogName, catalogPassword.Resource);
    var catalog = builder.AddPythonModule(catalogName, "../../catalog", catalogName)
        .WithUv(args: ["sync", "--locked"])
        .WithHttpEndpoint(env: "PORT")
        .WithEndpoint(name: "grpc", scheme: "http", env: "GRPC_PORT")
        .WithOtlpExporterIfEndpointAvailable(OtlpProtocol.HttpProtobuf)
        .WithHttpHealthCheck(healthPath, endpointName: "http")
        .WithEnvironment(databaseUrl, catalogDb.Resource.UriOf(catalogName, catalogPassword.Resource))
        .WithAccessTokensOf(keycloakIssuer)
        .WithEnvironment("GRPC_TOKEN", catalogToken)
        .WithEnvironment("SEED_CATEGORIES", "true")
        .WaitFor(catalogDb)
        .WaitFor(keycloak);
    // No WaitFor either way: without Catalog there are no Products to see, but Orders can still be paid and followed.
    api.WithEnvironment("Catalog__Address", catalog.GetEndpoint("grpc")).WithEnvironment("Catalog__Token", catalogToken);
    web.WithReference(catalog.GetEndpoint("http"));

    // Payment (043), written in TypeScript with Fastify. It has a database and a login of its own too. The payment provider is simulated: no real money moves.
    const string paymentName = "payment";
    var paymentPassword = AddSecret("payment-db-password");
    var paymentToken = AddSecret("payment-grpc-token");
    var paymentDb = postgres.AddDatabase("payment-db").WithOwner(paymentName, paymentPassword.Resource);
    var payment = builder.AddJavaScriptApp(paymentName, "../../payment", runScriptName: "start")
        .WithPnpm()
        .WithHttpEndpoint(env: "PORT")
        .WithEndpoint(name: "grpc", scheme: "http", env: "GRPC_PORT")
        .WithOtlpExporterIfEndpointAvailable(OtlpProtocol.HttpProtobuf)
        .WithHttpHealthCheck(healthPath, endpointName: "http")
        .WithEnvironment(databaseUrl, paymentDb.Resource.UriOf(paymentName, paymentPassword.Resource))
        .WithAccessTokensOf(keycloakIssuer)
        .WithEnvironment("GRPC_TOKEN", paymentToken)
        // Signs the provider's confirmations.
        .WithEnvironment("CONFIRMATION_KEY", AddSecret("payment-confirmation-key"))
        .WithEnvironment("SIMULATED_PROVIDER", "true")
        .WithDaprSidecar(sidecar => AddPubSub(sidecar, paymentName))
        .WaitFor(paymentDb)
        .WaitFor(redis)
        .WaitFor(keycloak);
    // No WaitFor: without the service, only paying is missing.
    web.WithReference(payment.GetEndpoint("http"));

    // Checkout (042), written in Go with Kratos: Orders, and the saga that takes each from placed to paid or cancelled. It
    // is the only one that knows all the others. It asks them with gRPC and tells the rest of the shop with events.
    const string checkoutName = "checkout";
    // Whole units of the currency. The Cart shows it and Checkout charges it.
    const string shippingFee = "30000";
    var checkoutPassword = AddSecret("checkout-db-password");
    var shopToken = AddSecret("shop-grpc-token");
    var checkoutDb = postgres.AddDatabase("checkout-db").WithOwner(checkoutName, checkoutPassword.Resource);
    // Without TLS a port can't tell HTTP/1.1 from HTTP/2, which gRPC needs. So gRPC has a port of its own.
    api.WithHttpEndpoint(name: "grpc")
        .WithEnvironment("Grpc__Port", api.GetEndpoint("grpc").Property(EndpointProperty.TargetPort))
        .WithEnvironment("Grpc__Token", shopToken)
        .WithEnvironment("Buying__ShippingFee", shippingFee);
    var checkout = builder.AddGoApp(checkoutName, "../../checkout", packagePath: "./cmd/server")
        .WithHttpEndpoint(env: "PORT")
        .WithOtlpExporterIfEndpointAvailable(OtlpProtocol.Grpc)
        .WithHttpHealthCheck(healthPath)
        .WithEnvironment("APP_API_TOKEN", daprAppApiToken)
        .WithEnvironment(databaseUrl, checkoutDb.Resource.UriOf(checkoutName, checkoutPassword.Resource))
        .WithEnvironment("TEMPORAL_ADDRESS", temporal.GetEndpoint("grpc").Property(EndpointProperty.HostAndPort))
        .WithEnvironment("TEMPORAL_NAMESPACE", "default")
        .WithAccessTokensOf(keycloakIssuer)
        .WithEnvironment("SHIPPING_FEE", shippingFee)
        .WithDaprSidecar(sidecar => ReceiveEvents(AddPubSub(sidecar, checkoutName)))
        .WaitFor(checkoutDb)
        .WaitFor(redis)
        .WaitFor(temporal)
        .WaitFor(keycloak);
    // No WaitFor: while one of these is away, Orders can still be read, and the saga goes on once it is back.
    Calls("CART", api.GetEndpoint("grpc"), shopToken);
    Calls("INVENTORY", api.GetEndpoint("grpc"), shopToken);
    Calls("CATALOG", catalog.GetEndpoint("grpc"), catalogToken);
    Calls("PAYMENT", payment.GetEndpoint("grpc"), paymentToken);
    web.WithReference(checkout.GetEndpoint("http"));

    void Calls(string service, EndpointReference endpoint, IResourceBuilder<ParameterResource> token) => checkout
        .WithEnvironment($"{service}_ADDRESS", endpoint.Property(EndpointProperty.HostAndPort))
        .WithEnvironment($"{service}_TOKEN", token);

    // The sidecar resource has no WithEnvironment; the toolkit copies environment callbacks from it onto the
    // daprd process. daprd then sends the token as the dapr-api-token header.
    IResourceBuilder<IDaprSidecarResource> ReceiveEvents(IResourceBuilder<IDaprSidecarResource> sidecar) =>
        sidecar.WithAnnotation(new EnvironmentCallbackAnnotation(c => c.EnvironmentVariables["APP_API_TOKEN"] = daprAppApiToken.Resource));

    IResourceBuilder<IDaprSidecarResource> AddPubSub(IResourceBuilder<IDaprSidecarResource> sidecar, string appId) => sidecar
        // Only pub/sub is used. With the addresses left at their defaults, daprd waits for a placement and a
        // scheduler service that `dapr init --slim` doesn't start, and never reports healthy.
        .WithOptions(new DaprSidecarOptions { AppId = appId, PlacementHostAddress = "", SchedulerHostAddress = "" })
        .WithReference(pubsub);
}

builder.Build().Run();

IResourceBuilder<ParameterResource> AddSecret(string name) =>
    builder.AddParameter(name, new GenerateParameterDefault { MinLength = 24, Special = false }, secret: true, persist: true);
