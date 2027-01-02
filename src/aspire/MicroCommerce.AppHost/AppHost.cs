using Aspire.Hosting.Dotnet;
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
// the browser sign-in needs Keycloak on 8080 and the shop on 5173 (see the realm file).
var fixedPorts = builder.Configuration.GetValue("FixedPorts", !ephemeral);

// --WebPort pins only the port at which the browser opens the shop. The browser e2e suite passes 5174, the realm's second
// redirect URI, so it can run next to a dev run on 5173 and 8080; Keycloak keeps a random port.
var webPort = builder.Configuration.GetValue<int?>("WebPort");

// Where every service of ours says that it is well.
const string healthPath = "/health";
// What tells a service where its database is, and how to sign in there. The C# services take .NET's own form of it.
const string databaseUrl = "DATABASE_URL";
const string databaseConnection = "ConnectionStrings__database";
// In the cluster every service has an address of its own, so they all use the same two ports. Here Aspire finds free ones.
int? httpPort = publishing ? 8080 : null;
int? grpcPort = publishing ? 8081 : null;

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
    // Temporal's own home folder: Docker gives a new volume the owner of the folder it covers, and Temporal doesn't run as
    // root. In a folder that the image doesn't have, it couldn't create its database.
    temporal.WithArgs("--db-filename", "/home/temporal/temporal.db")
        .WithVolume("temporal-data", "/home/temporal").WithLifetime(ContainerLifetime.Persistent);
}

// The official image with pgvector added, for Catalog's search by meaning. It comes after the data volume: Aspire looks at
// the image's tag to decide where the volume goes, and takes this one for PostgreSQL 1.
postgres.WithImage("pgvector/pgvector", "1.0.0-pg18");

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

// Inventory (041), written in C#: the Stock of each Product, and the units that are held for Orders.
const string inventoryName = "inventory";
var inventoryDb = postgres.AddServiceDatabase(inventoryName);
var inventory = AddCSharpService(inventoryName, "../../inventory/MicroCommerce.Inventory/MicroCommerce.Inventory.csproj", inventoryDb);

// Not used any more. Data volumes from before ClickHouse was removed hold a logical replication slot, and
// PostgreSQL refuses to start on one without this. The limit keeps the slot from filling the disk.
if (!publishing) postgres.WithArgs("-c", "wal_level=logical", "-c", "max_slot_wal_keep_size=1GB");

var web = builder.AddViteApp("web", "../../web")
    .WithPnpm()
    .WithEnvironment("VITE_OIDC_AUTHORITY", keycloakIssuer)
    .WithEnvironment("VITE_OIDC_CLIENT_ID", "micro-commerce-web")
    .WithExternalHttpEndpoints()
    // Healthy only once Vite serves the page, not as soon as its process starts.
    .WithHttpHealthCheck("/")
    .WaitFor(keycloak);

if (!publishing)
{
    // The browser's telemetry goes through the API gateway to the dashboard (035). This tells Vite that there is one. Test
    // runs have no dashboard, and so no browser telemetry.
    web.WithOtlpExporterIfEndpointAvailable(OtlpProtocol.HttpProtobuf);
}

if (ephemeral)
{
    // Vite allows one dev server per project. Test runs start next to each other and next to a dev run.
    web.WithArgs("--bypass-lock");
}

// The notification service (019), written in Go with Kratos. Nobody calls it: it listens to the other services' events and
// keeps its Notifications in a database of its own. Mailpit catches its emails and shows them on its own page, so none
// reaches a real mailbox.
var mailpit = builder.AddContainer("mailpit", "axllent/mailpit", "v1.35.1")
    .WithHttpEndpoint(targetPort: 8025, name: "http")
    .WithEndpoint(targetPort: 1025, name: "smtp")
    .WithHttpHealthCheck("/readyz");
if (!ephemeral) mailpit.WithLifetime(ContainerLifetime.Persistent);
var smtp = mailpit.GetEndpoint("smtp");

const string notificationsName = "notifications";
var notificationsDb = postgres.AddServiceDatabase(notificationsName);
// Published from the Dockerfile in its folder, which also needs the folder next to it: the chassis that the Go services share.
var notifications = builder.AddGoApp(notificationsName, "../../notifications", packagePath: "./cmd/server")
    .WithHttpEndpoint(env: "PORT", targetPort: httpPort)
    .WithOtlpExporterIfEndpointAvailable(OtlpProtocol.Grpc)
    .WithHttpHealthCheck(healthPath)
    .WithEnvironment("APP_API_TOKEN", daprAppApiToken)
    .WithEnvironment(databaseUrl, notificationsDb.Uri)
    .WithEnvironment("TEMPORAL_ADDRESS", temporal.GetEndpoint("grpc").Property(EndpointProperty.HostAndPort))
    .WithEnvironment("TEMPORAL_NAMESPACE", "default")
    .WithAccessTokensOf(keycloakIssuer)
    .WithEnvironment("KEYCLOAK_CLIENT_ID", "micro-commerce-notifications")
    .WithEnvironment("KEYCLOAK_CLIENT_SECRET", notificationsClientSecret)
    .WithEnvironment("SMTP_HOST", smtp.Property(EndpointProperty.Host))
    .WithEnvironment("SMTP_PORT", smtp.Property(EndpointProperty.Port))
    .WithEnvironment("MAIL_FROM", "no-reply@micro-commerce.test")
    .WaitFor(notificationsDb.Database)
    .WaitFor(redis)
    .WaitFor(temporal)
    .WaitFor(keycloak)
    .PublishAsDockerFile(container => container.WithDockerfile("../..", "notifications/Dockerfile"));

// The API gateway: the one address that the browser opens. It passes each path on to the service that answers it, and all
// others to the web app. The realm registers http://localhost:5173 (development and the cluster) and http://localhost:5174
// (e2e suite) as the shop's addresses.
// No WaitFor: while a service is away, only its own part of the shop is missing.
var gateway = builder.AddGateway(webPort ?? (fixedPorts && !publishing ? 5173 : null), pinned: webPort is not null)
    .ChecksTokensOf(keycloak, "micro-commerce")
    .KnowsWhere("WEB", web.GetEndpoint("http"))
    .KnowsWhere("INVENTORY", inventory.GetEndpoint("http"))
    .KnowsWhere("NOTIFICATIONS", notifications.GetEndpoint("http"));
if (!publishing)
{
    gateway.WithContainerFiles("/etc/envoy", "../../gateway"); // The cluster gets a ConfigMap.
    // Signing in only works at the gateway's address, so the dashboard shows that one.
    web.WithUrlForEndpoint("http", url => url.DisplayLocation = UrlDisplayLocation.DetailsOnly);
    notifications.WithEnvironment("WEB_URL", gateway.GetEndpoint("http"));
}

// Media (039), written in Rust with axum: takes image files in and gives them out in the sizes that a page needs.
// Aspire's own Rust integration is still a preview.
var media = builder.AddExecutable("media", "cargo", "../../media", "run", "--quiet")
    .WithHttpEndpoint(env: "PORT", targetPort: httpPort)
    .WithOtlpExporterIfEndpointAvailable(OtlpProtocol.HttpProtobuf)
    .WithHttpHealthCheck(healthPath)
    .WithEnvironment("STORAGE_CONNECTION_STRING", blobs)
    // On Linux, memory goes back to the system after each image. Otherwise every thread keeps some of it.
    .WithEnvironment("MALLOC_ARENA_MAX", "1")
    .WithAccessTokensOf(keycloakIssuer)
    .WaitFor(blobs)
    .WaitFor(keycloak)
    .PublishAsDockerFile();
gateway.KnowsWhere("MEDIA", media.GetEndpoint("http"));

// Catalog (038), written in Python with FastAPI. Every service has a database and a login of its own, so it
// can't read another one's tables.
const string catalogName = "catalog";
var catalogToken = AddSecret("catalog-grpc-token");
var catalogDb = postgres.AddServiceDatabase(catalogName, extension: "vector");
var catalog = builder.AddPythonModule(catalogName, "../../catalog", catalogName)
    .WithUv(args: ["sync", "--locked"])
    .WithHttpEndpoint(env: "PORT", targetPort: httpPort)
    .WithEndpoint(name: "grpc", scheme: "http", env: "GRPC_PORT", targetPort: grpcPort)
    .WithOtlpExporterIfEndpointAvailable(OtlpProtocol.HttpProtobuf)
    .WithHttpHealthCheck(healthPath, endpointName: "http")
    .WithEnvironment(databaseUrl, catalogDb.Uri)
    .WithAccessTokensOf(keycloakIssuer)
    .WithEnvironment("GRPC_TOKEN", catalogToken)
    .WithEnvironment("SEED_CATEGORIES", "true")
    .WaitFor(catalogDb.Database)
    .WaitFor(keycloak);
// Search by meaning takes about 400 MB of memory while someone searches, and a download of several hundred MB the first
// time. --SearchByMeaning=false turns it off, as test runs do; then search only looks at words.
// The cluster doesn't have the model yet.
if (!publishing && builder.Configuration.GetValue("SearchByMeaning", !ephemeral))
{
    catalog.WithEmbeddings(ephemeral);
    // Decides for whom it is on, while the shop runs. No other part of the shop has a flag yet.
    catalog.WithEnvironment("FLAGS_ADDRESS", builder.AddFlags().GetEndpoint("sync").Property(EndpointProperty.HostAndPort));
}
gateway.KnowsWhere("CATALOG", catalog.GetEndpoint("http"));

// Payment (043), written in TypeScript with Fastify. The payment provider is simulated: no real money moves.
const string paymentName = "payment";
var paymentToken = AddSecret("payment-grpc-token");
var paymentDb = postgres.AddServiceDatabase(paymentName);
var payment = builder.AddJavaScriptApp(paymentName, "../../payment", runScriptName: "start")
    .WithPnpm()
    .WithHttpEndpoint(env: "PORT", targetPort: httpPort)
    .WithEndpoint(name: "grpc", scheme: "http", env: "GRPC_PORT", targetPort: grpcPort)
    .WithOtlpExporterIfEndpointAvailable(OtlpProtocol.HttpProtobuf)
    .WithHttpHealthCheck(healthPath, endpointName: "http")
    .WithEnvironment(databaseUrl, paymentDb.Uri)
    .WithAccessTokensOf(keycloakIssuer)
    .WithEnvironment("GRPC_TOKEN", paymentToken)
    // Signs the provider's confirmations.
    .WithEnvironment("CONFIRMATION_KEY", AddSecret("payment-confirmation-key"))
    .WithEnvironment("SIMULATED_PROVIDER", "true")
    .WaitFor(paymentDb.Database)
    .WaitFor(redis)
    .WaitFor(keycloak)
    // Aspire insists on hearing how it starts, although the Dockerfile already says it.
    .PublishAsDockerFile(container => container.WithEntrypoint("/nodejs/bin/node").WithArgs("--import", "./src/telemetry.ts", "./src/main.ts"));
gateway.KnowsWhere("PAYMENT", payment.GetEndpoint("http"));

// Cart (040), written in C#: what each Account is about to buy. It asks Catalog what a Product costs and Inventory
// whether there is enough of it.
const string cartName = "cart";
// Whole units of the currency. The Cart shows it and Checkout charges it.
const string shippingFee = "30000";
var cartToken = AddSecret("cart-grpc-token");
var inventoryToken = AddSecret("inventory-grpc-token");
var cart = AddCSharpService(cartName, "../../cart/MicroCommerce.Cart/MicroCommerce.Cart.csproj", postgres.AddServiceDatabase(cartName));
TakesCalls(cart, cartToken);
TakesCalls(inventory, inventoryToken);
cart.WithEnvironment("Catalog__Address", catalog.GetEndpoint("grpc"))
    .WithEnvironment("Catalog__Token", catalogToken)
    .WithEnvironment("Inventory__Address", inventory.GetEndpoint("grpc"))
    .WithEnvironment("Inventory__Token", inventoryToken)
    .WithEnvironment("Cart__ShippingFee", shippingFee);
gateway.KnowsWhere("CART", cart.GetEndpoint("http"));

// Checkout (042), written in Go with Kratos: Orders, and the saga that takes each from placed to paid or cancelled. It
// is the only one that knows all the others. It asks them with gRPC and tells the rest of the shop with events.
const string checkoutName = "checkout";
var checkoutDb = postgres.AddServiceDatabase(checkoutName);
var checkout = builder.AddGoApp(checkoutName, "../../checkout", packagePath: "./cmd/server")
    .WithHttpEndpoint(env: "PORT", targetPort: httpPort)
    .WithOtlpExporterIfEndpointAvailable(OtlpProtocol.Grpc)
    .WithHttpHealthCheck(healthPath)
    .WithEnvironment("APP_API_TOKEN", daprAppApiToken)
    .WithEnvironment(databaseUrl, checkoutDb.Uri)
    .WithEnvironment("TEMPORAL_ADDRESS", temporal.GetEndpoint("grpc").Property(EndpointProperty.HostAndPort))
    .WithEnvironment("TEMPORAL_NAMESPACE", "default")
    .WithAccessTokensOf(keycloakIssuer)
    .WithEnvironment("SHIPPING_FEE", shippingFee)
    .WaitFor(checkoutDb.Database)
    .WaitFor(redis)
    .WaitFor(temporal)
    .WaitFor(keycloak)
    .PublishAsDockerFile(container => container.WithDockerfile("../..", "checkout/Dockerfile"));
// No WaitFor: while one of these is away, Orders can still be read, and the saga goes on once it is back.
Calls("CART", cart.GetEndpoint("grpc"), cartToken);
Calls("INVENTORY", inventory.GetEndpoint("grpc"), inventoryToken);
Calls("CATALOG", catalog.GetEndpoint("grpc"), catalogToken);
Calls("PAYMENT", payment.GetEndpoint("grpc"), paymentToken);
gateway.KnowsWhere("CHECKOUT", checkout.GetEndpoint("http"));

if (publishing)
{
    builder.AddMarketplaceKubernetes(new(gateway, web, cart, catalog, checkout, inventory, media, notifications, payment), postgres, redis, temporal, keycloak);
}
else
{
    AddDaprSidecars();
}

// Without TLS a port can't tell HTTP/1.1 from HTTP/2, which gRPC needs. So gRPC has a port of its own.
void TakesCalls(IResourceBuilder<DotnetProjectResource> service, IResourceBuilder<ParameterResource> token) => service
    .WithHttpEndpoint(name: "grpc", targetPort: grpcPort)
    .WithEnvironment("Grpc__Port", service.GetEndpoint("grpc").Property(EndpointProperty.TargetPort))
    .WithEnvironment("Grpc__Token", token);

void Calls(string service, EndpointReference endpoint, IResourceBuilder<ParameterResource> token) => checkout
    .WithEnvironment($"{service}_ADDRESS", endpoint.Property(EndpointProperty.HostAndPort))
    .WithEnvironment($"{service}_TOKEN", token);

builder.Build().Run();

IResourceBuilder<ParameterResource> AddSecret(string name) => builder.AddGeneratedSecret(name);

IResourceBuilder<DotnetProjectResource> AddCSharpService(string name, string project, ServiceDatabase database) =>
    builder.AddDotnetProject(name, project)
        .WithExternalHttpEndpoints()
        // Over plain HTTP, so the check doesn't depend on the machine trusting the ASP.NET dev certificate.
        .WithHttpHealthCheck(healthPath, endpointName: "http")
        .WithEnvironment(databaseConnection, database.ConnectionString)
        .WithEnvironment("Authentication__Schemes__Bearer__Authority", keycloakIssuer)
        .WaitFor(database.Database)
        .WaitFor(keycloak);

// Payment only sends events, Notifications only receives them, and Checkout does both.
void AddDaprSidecars()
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

    notifications.WithDaprSidecar(sidecar => ReceiveEvents(AddPubSub(sidecar, notificationsName)));
    payment.WithDaprSidecar(sidecar => AddPubSub(sidecar, paymentName));
    checkout.WithDaprSidecar(sidecar => ReceiveEvents(AddPubSub(sidecar, checkoutName)));

    // The sidecar resource has no WithEnvironment; the toolkit copies environment callbacks from it onto the
    // daprd process. daprd then sends the token as the dapr-api-token header.
    IResourceBuilder<IDaprSidecarResource> ReceiveEvents(IResourceBuilder<IDaprSidecarResource> sidecar) =>
        sidecar.WithAnnotation(new EnvironmentCallbackAnnotation(c => c.EnvironmentVariables["APP_API_TOKEN"] = daprAppApiToken.Resource));

    IResourceBuilder<IDaprSidecarResource> AddPubSub(IResourceBuilder<IDaprSidecarResource> sidecar, string appId) => sidecar
        // Only pub/sub is used. With the addresses left at their defaults, daprd waits for a placement and a
        // scheduler service that `dapr init --slim` doesn't start, and never reports healthy.
        .WithOptions(new DaprSidecarOptions
        {
            AppId = appId,
            PlacementHostAddress = "",
            SchedulerHostAddress = "",
            // Only this machine may use Dapr. That doesn't cover every port, so dapr.yaml closes the rest.
            DaprListenAddresses = "127.0.0.1",
            Config = Path.Combine(builder.AppHostDirectory, "../../../deploy/k8s/marketplace/base/dapr.yaml"),
        })
        .WithReference(pubsub);
}
