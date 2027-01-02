using Aspire.Hosting.Dotnet;
using Aspire.Hosting.Go;
using Aspire.Hosting.JavaScript;
using Aspire.Hosting.Kubernetes;
using Aspire.Hosting.Kubernetes.Resources;
using Aspire.Hosting.Python;
using YamlDotNet.Serialization;

namespace MicroCommerce.AppHost;

/// <summary>
/// What `aspire deploy` adds to the shared model for a local Kubernetes cluster (031): persistent
/// volumes, probes, autoscaling and the Dapr sidecar. Local runs never call this.
/// </summary>
internal static class KubernetesDeployment
{
    /// <summary>The shop's own parts, which all run in several copies.</summary>
    public sealed record Services(
        IResourceBuilder<ContainerResource> Gateway,
        IResourceBuilder<ViteAppResource> Web,
        IResourceBuilder<DotnetProjectResource> Cart,
        IResourceBuilder<PythonAppResource> Catalog,
        IResourceBuilder<GoAppResource> Checkout,
        IResourceBuilder<DotnetProjectResource> Inventory,
        IResourceBuilder<ExecutableResource> Media,
        IResourceBuilder<GoAppResource> Notifications,
        IResourceBuilder<JavaScriptAppResource> Payment);

    // deploy/terraform/kind.tf maps these node ports to localhost:5173 and localhost:8080, the addresses the
    // Keycloak realm and the web app's .env.production expect.
    private const int WebNodePort = 30173;
    private const int KeycloakNodePort = 30080;
    private const string KeycloakPublicUrl = "http://localhost:8080";
    private const string WebPublicUrl = "http://localhost:5173";

    private const string DaprImage = "daprio/daprd:1.19.3";

    private const string PubSubComponent = """
        apiVersion: dapr.io/v1alpha1
        kind: Component
        metadata:
          name: secretstore
        spec:
          type: secretstores.local.env
          version: v1
        ---
        apiVersion: dapr.io/v1alpha1
        kind: Component
        metadata:
          name: pubsub
        spec:
          type: pubsub.redis
          version: v1
          metadata:
            - name: redisHost
              value: redis-service:6379
            - name: redisPassword
              secretKeyRef:
                name: REDIS_PASSWORD
                key: REDIS_PASSWORD
        auth:
          secretStore: secretstore
        """;

    /// <summary>
    /// Azurite as an ordinary container. In publish mode the Azure Storage resource would provision a real
    /// storage account, which a local cluster doesn't have.
    /// </summary>
    public static IResourceBuilder<IResourceWithConnectionString> AddClusterStorage(
        this IDistributedApplicationBuilder builder, string name, string connectionName)
    {
        // 64 letters and digits are also valid base64, which is what an account key must be.
        var key = builder.AddParameter("storage-account-key",
            new GenerateParameterDefault { MinLength = 64, Special = false }, secret: true, persist: true);
        var azurite = builder.AddContainer(name, "mcr.microsoft.com/azure-storage/azurite", "3.38.0")
            .WithArgs("azurite-blob", "--blobHost", "0.0.0.0", "--location", "/data", "--disableProductStyleUrl")
            .WithEnvironment("AZURITE_ACCOUNTS", ReferenceExpression.Create($"marketplace:{key}"))
            .WithHttpEndpoint(targetPort: 10000, name: "blob")
            .PublishAsKubernetesService(k => Container(k).ReadinessProbe = TcpProbe(10000));

        return builder.AddConnectionString(connectionName, ReferenceExpression.Create(
            $"DefaultEndpointsProtocol=http;AccountName=marketplace;AccountKey={key};BlobEndpoint={azurite.GetEndpoint("blob")}/marketplace;"));
    }

    public static void AddMarketplaceKubernetes(
        this IDistributedApplicationBuilder builder,
        Services services,
        IResourceBuilder<PostgresServerResource> postgres,
        IResourceBuilder<RedisResource> redis,
        IResourceBuilder<ContainerResource> temporal,
        IResourceBuilder<KeycloakResource> keycloak)
    {
        var k8s = builder.AddKubernetesEnvironment("k8s")
            .WithHelm(helm => helm.WithNamespace("marketplace").WithReleaseName("marketplace").WithChartName("marketplace"));
        EndpointReference? telemetry = null;
        k8s.WithDashboard(dashboard => telemetry = dashboard.GetEndpoint("otlp-http"));

        // The registry that OpenTofu starts next to the cluster. Only `aspire deploy` pushes there: Argo CD
        // deploys deploy/k8s with images from GHCR (036).
#pragma warning disable ASPIRECOMPUTE003 // Container registries are experimental
        var registry = builder.AddContainerRegistry("registry", "localhost:5001");
        services.Web.WithContainerRegistry(registry);
        services.Cart.WithContainerRegistry(registry);
        services.Catalog.WithContainerRegistry(registry);
        services.Checkout.WithContainerRegistry(registry);
        services.Inventory.WithContainerRegistry(registry);
        services.Media.WithContainerRegistry(registry);
        services.Notifications.WithContainerRegistry(registry);
        services.Payment.WithContainerRegistry(registry);
#pragma warning restore ASPIRECOMPUTE003

        var deploy = Path.Combine(builder.AppHostDirectory, "../../../deploy/k8s");
        postgres.WithPersistentVolume(k8s.AddPersistentVolume("postgres-data").WithCapacity("2Gi"))
            .PublishAsKubernetesService(k =>
            {
                Container(k).ReadinessProbe = Probe(p => p.Exec = new() { Command = { "pg_isready", "-U", "postgres" } });
                AddConfigMap(k, "postgres-databases", "databases", "/docker-entrypoint-initdb.d", Files(Path.Combine(deploy, "infra/postgres"), "databases.sh"));
            });
        redis.WithPersistentVolume(k8s.AddPersistentVolume("redis-data").WithCapacity("1Gi"))
            .PublishAsKubernetesService(k => Container(k).ReadinessProbe = TcpProbe(6379));
        temporal.WithPersistentVolume(k8s.AddPersistentVolume("temporal-data").WithCapacity("1Gi"))
            .PublishAsKubernetesService(k => Container(k).ReadinessProbe = TcpProbe(7233));
        var storage = builder.CreateResourceBuilder(builder.Resources.OfType<ContainerResource>().Single(r => r.Name == "storage"));
        storage.WithPersistentVolume(k8s.AddPersistentVolume("storage-data").WithCapacity("2Gi"), "/data");

        ConfigureKeycloak(keycloak.WithPersistentVolume(k8s.AddPersistentVolume("keycloak-data").WithCapacity("1Gi")), deploy);
        var dapr = File.ReadAllText(Path.Combine(deploy, "marketplace/base/dapr.yaml"));
        ConfigureGateway(services.Gateway, telemetry ?? throw new InvalidOperationException("The dashboard has no endpoint."), Path.Combine(builder.AppHostDirectory, "../../gateway"));
        ConfigureWeb(services.Web);
        ConfigureInventory(services.Inventory);
        ConfigureCSharpService(services.Cart, _ => { });
        ConfigureService(services.Catalog, memoryLimit: "512Mi", hasAlive: false);
        ConfigureService(services.Media, memoryLimit: "1Gi", hasAlive: false); // Unpacked, the largest photo takes 100 MB and more.
        ConfigureService(services.Payment, memoryLimit: "512Mi", hasAlive: false, dapr);
        ConfigureService(services.Checkout, dapr: dapr);
        // Where the links in the emails go.
        ConfigureService(services.Notifications.WithEnvironment("WEB_URL", WebPublicUrl), dapr: dapr, configure: ScaleOnWaitingWork);
    }

    /// <summary>A service that is published from a Dockerfile.</summary>
    /// <param name="service">The service.</param>
    /// <param name="memoryLimit">How much it may use before it is restarted.</param>
    /// <param name="hasAlive">Whether it says that it runs, also while its database is away. Otherwise an open port has to do.</param>
    /// <param name="dapr">Dapr's configuration, if the service sends or receives events.</param>
    /// <param name="configure">What else it needs.</param>
    private static void ConfigureService<T>(
        IResourceBuilder<T> service, string memoryLimit = "256Mi", bool hasAlive = true, string? dapr = null,
        Action<KubernetesResource>? configure = null)
        where T : IComputeResource => service
        .PublishAsKubernetesService(k =>
        {
            var container = Container(k);
            AddServiceProbes(container, hasAlive);
            container.Resources = Resources(cpu: "50m", memory: "64Mi", memoryLimit);

            if (dapr is not null) AddDaprSidecar(k, service.Resource.Name, dapr);
            RunSeveralCopies(k);
            configure?.Invoke(k);
        });

    /// <summary>KEDA adds copies when work waits in Temporal. The same as autoscaler.yaml in deploy/k8s, which says why.</summary>
    private static void ScaleOnWaitingWork(KubernetesResource k)
    {
        ((Deployment)k.Workload!).Spec.Replicas = null;
        k.AdditionalResources.Add(new Manifest("keda.sh/v1alpha1", "ScaledObject", Container(k).Name)
        {
            Spec =
            {
                ["scaleTargetRef"] = new { name = k.Workload!.Metadata.Name },
                ["minReplicaCount"] = 2,
                ["maxReplicaCount"] = 4,
                ["advanced"] = new { horizontalPodAutoscalerConfig = new { behavior = new { scaleDown = new { stabilizationWindowSeconds = 60 } } } },
                ["triggers"] = new[]
                {
                    new
                    {
                        type = "temporal",
                        metadata = new Dictionary<string, string>
                        {
                            ["endpoint"] = "temporal-service:7233",
                            ["namespace"] = "default",
                            ["taskQueue"] = "notifications",
                            ["queueTypes"] = "workflow,activity",
                            ["targetQueueSize"] = "50",
                        },
                    },
                },
            },
        });
    }

    private static void ConfigureKeycloak(IResourceBuilder<KeycloakResource> keycloak, string deploy) => keycloak
        // Tokens always carry the browser's address as issuer; a service fetches the keys over the cluster address.
        .WithEnvironment("KC_HOSTNAME", KeycloakPublicUrl)
        .WithEnvironment("KC_HOSTNAME_BACKCHANNEL_DYNAMIC", "true")
        .WithEnvironment("KC_HTTP_ENABLED", "true")
        .PublishAsKubernetesService(k =>
        {
            AddConfigMap(k, "keycloak-realms", "realms", "/opt/keycloak/data/import", Files(Path.Combine(deploy, "infra/keycloak/realms"), "micro-commerce-realm.json"));
            Container(k).ReadinessProbe = HttpProbe("/health/ready", 9000);
            ExposeOnNode(k, KeycloakNodePort);
        });

    private static void ConfigureInventory(IResourceBuilder<DotnetProjectResource> inventory) => ConfigureCSharpService(inventory, k =>
    {
        // Load, not the chart, decides the number of copies: a redeploy must not reset it.
        ((Deployment)k.Workload!).Spec.Replicas = null;
        k.AdditionalResources.Add(new Manifest("autoscaling/v2", "HorizontalPodAutoscaler", Container(k).Name)
        {
            Spec =
            {
                ["scaleTargetRef"] = new { apiVersion = "apps/v1", kind = "Deployment", name = k.Workload!.Metadata.Name },
                ["minReplicas"] = 2,
                ["maxReplicas"] = 6,
                ["metrics"] = new[]
                {
                    new { type = "Resource", resource = new { name = "cpu", target = new { type = "Utilization", averageUtilization = 70 } } },
                },
                // The default of 5 minutes makes scaling down hard to watch.
                ["behavior"] = new { scaleDown = new { stabilizationWindowSeconds = 60 } },
            },
        });
    });

    private static void ConfigureCSharpService(IResourceBuilder<DotnetProjectResource> service, Action<KubernetesResource> configure) => service
        // The cluster runs it in Production, so what Development turns on by itself is named here.
        .WithEnvironment("Database__MigrateOnStartup", "true")
        .WithEnvironment("HealthEndpoints__Enabled", "true")
        .WithEnvironment("Authentication__Schemes__Bearer__RequireHttpsMetadata", "false")
        .PublishAsKubernetesService(k =>
        {
            var container = Container(k);
            AddServiceProbes(container);
            container.Resources = Resources(cpu: "250m", memory: "256Mi", memoryLimit: "768Mi");
            RunSeveralCopies(k);
            configure(k);
        });

    private static void ConfigureGateway(IResourceBuilder<ContainerResource> gateway, EndpointReference telemetry, string configuration) => gateway
        // A token names the address at which the browser opened Keycloak.
        .WithEnvironment("OIDC_ISSUER", $"{KeycloakPublicUrl}/realms/micro-commerce")
        // The browser's telemetry (035) and its own. The dashboard takes it over plain HTTP inside the cluster.
        .WithEnvironment("OTEL_EXPORTER_OTLP_ENDPOINT", telemetry)
        .PublishAsKubernetesService(k =>
        {
            var container = Container(k);
            container.LivenessProbe = HttpProbe("/health", 8080, period: 10, failures: 3);
            container.ReadinessProbe = HttpProbe("/health", 8080, period: 5, failures: 2);
            container.Resources = Resources(cpu: "50m", memory: "64Mi");
            AddConfigMap(k, "gateway-files", "configuration", "/etc/envoy", Files(configuration, "envoy.yaml", "start.sh", "stop.sh"));
            RunSeveralCopies(k);
            container.Lifecycle = new() { PreStop = new() { Exec = new() { Command = { "/bin/bash", "/etc/envoy/stop.sh" } }, Sleep = null!, HttpGet = null!, TcpSocket = null! } };
            ExposeOnNode(k, WebNodePort);
        });

    private static void ConfigureWeb(IResourceBuilder<ViteAppResource> web) => web
        .PublishAsStaticWebsite()
        // The static file server has no fallback for client-side routes such as /products/{id}, so every
        // path without a file is proxied back to it as index.html.
        .WithEnvironment("REVERSEPROXY__ROUTES__spa__CLUSTERID", "spa")
        .WithEnvironment("REVERSEPROXY__ROUTES__spa__MATCH__PATH", "/{**path}")
        .WithEnvironment("REVERSEPROXY__ROUTES__spa__ORDER", "1000")
        .WithEnvironment("REVERSEPROXY__ROUTES__spa__TRANSFORMS__0__PathSet", "/index.html")
        .WithEnvironment("REVERSEPROXY__CLUSTERS__spa__DESTINATIONS__self__ADDRESS",
            ReferenceExpression.Create($"http://localhost:{web.GetEndpoint("http").Property(EndpointProperty.TargetPort)}"))
        .PublishAsKubernetesService(k =>
        {
            var container = Container(k);
            var port = web.GetEndpoint("http").TargetPort!.Value;
            container.LivenessProbe = HttpProbe("/", port, period: 10, failures: 3);
            container.ReadinessProbe = HttpProbe("/", port, period: 5, failures: 2);
            container.Resources = Resources(cpu: "50m", memory: "64Mi");
            RunSeveralCopies(k);
        });

    /// <summary>
    /// daprd as a native sidecar: it starts before the service and stops after it. Only pub/sub is used, so the
    /// Dapr control plane isn't needed. A service that receives events checks the token that daprd sends.
    /// </summary>
    private static void AddDaprSidecar(KubernetesResource k, string appId, string configuration)
    {
        var sidecar = new ContainerV1
        {
            Name = "daprd",
            Image = DaprImage,
            RestartPolicy = "Always",
            Command = { "/daprd" },
            Args =
            {
                "--app-id", appId, "--app-port", "8080", "--resources-path", "/components", "--config", "/components/dapr.yaml",
                // Only the service next to it may use Dapr. That doesn't cover every port, so dapr.yaml closes the rest.
                "--dapr-listen-addresses", "127.0.0.1",
                "--placement-host-address", "", "--scheduler-host-address", "",
            },
            Env =
            {
                new() { Name = "REDIS_PASSWORD", ValueFrom = new() { SecretKeyRef = new() { Name = "redis-secrets", Key = "REDIS_PASSWORD" } } },
                // Payment has none, because it receives nothing.
                new() { Name = "APP_API_TOKEN", ValueFrom = new() { SecretKeyRef = new() { Name = $"{appId}-secrets", Key = "APP_API_TOKEN", Optional = true } } },
            },
            Resources = Resources(cpu: "50m", memory: "64Mi"),
        };
        k.Workload!.PodTemplate.Spec.InitContainers.Add(sidecar);
        AddConfigMap(k, $"{appId}-dapr-components", "components", "/components",
            new() { ["pubsub.yaml"] = PubSubComponent, ["dapr.yaml"] = configuration }, sidecar);
    }

    /// <summary>Two copies on different nodes where possible, replaced one at a time and drained before they stop.</summary>
    private static void RunSeveralCopies(KubernetesResource k)
    {
        var deployment = (Deployment)k.Workload!;
        var labels = deployment.Spec.Template.Metadata.Labels;
        deployment.Spec.Replicas = 2;
        deployment.Spec.Strategy.RollingUpdate!.MaxUnavailable = 0;
        // Kubernetes stops routing to a stopping pod and tells it to exit at the same time. Waiting first
        // means no request arrives after the process has closed its port.
        // The nulls clear Aspire's empty defaults: Kubernetes accepts one handler only.
        Container(k).Lifecycle = new() { PreStop = new() { Sleep = new() { Seconds = 5 }, Exec = null!, HttpGet = null!, TcpSocket = null! } };

        var spread = new TopologySpreadConstraintV1
        {
            MaxSkew = 1,
            TopologyKey = "kubernetes.io/hostname",
            WhenUnsatisfiable = "ScheduleAnyway",
            LabelSelector = new(),
        };
        foreach (var (key, value) in labels) spread.LabelSelector.MatchLabels[key] = value;
        deployment.Spec.Template.Spec.TopologySpreadConstraints.Add(spread);

        k.AdditionalResources.Add(new Manifest("policy/v1", "PodDisruptionBudget", Container(k).Name)
        {
            Spec = { ["minAvailable"] = 1, ["selector"] = new { matchLabels = labels } },
        });
    }

    private static void ExposeOnNode(KubernetesResource k, int nodePort)
    {
        k.Service!.Spec.Type = "NodePort";
        k.Service.Spec.Ports.Single(p => p.Name == "http").NodePort = nodePort;
    }

    private static void AddConfigMap(
        KubernetesResource k, string name, string volume, string mountPath, Dictionary<string, string> files, ContainerV1? container = null)
    {
        var configMap = new ConfigMap { Metadata = { Name = name } };
        foreach (var (file, content) in files) configMap.Data[file] = content;
        k.AdditionalResources.Add(configMap);
        k.Workload!.PodTemplate.Spec.Volumes.Add(new() { Name = volume, ConfigMap = new() { Name = name } });
        (container ?? Container(k)).VolumeMounts.Add(new() { Name = volume, MountPath = mountPath, ReadOnly = true });
    }

    private static Dictionary<string, string> Files(string folder, params string[] names) => names.ToDictionary(n => n, n => File.ReadAllText(Path.Combine(folder, n)));

    private static ContainerV1 Container(KubernetesResource k) => k.Workload!.PodTemplate.Spec.Containers.Single();

    private static void AddServiceProbes(ContainerV1 container, bool hasAlive = true)
    {
        container.StartupProbe = Alive(period: 2, failures: 60);
        container.LivenessProbe = Alive(period: 10, failures: 3);
        container.ReadinessProbe = HttpProbe("/health", 8080, period: 5, failures: 2);

        ProbeV1 Alive(int period, int failures)
        {
            if (hasAlive) return HttpProbe("/alive", 8080, period, failures);
            var probe = TcpProbe(8080);
            (probe.PeriodSeconds, probe.FailureThreshold) = (period, failures);
            return probe;
        }
    }

    private static ProbeV1 TcpProbe(int port) => Probe(p => p.TcpSocket = new() { Port = port });

    private static ProbeV1 HttpProbe(string path, int port, int period = 5, int failures = 3) => Probe(p =>
    {
        p.HttpGet = new() { Path = path, Port = port };
        p.PeriodSeconds = period;
        p.FailureThreshold = failures;
    });

    private static ProbeV1 Probe(Action<ProbeV1> configure)
    {
        var probe = new ProbeV1 { PeriodSeconds = 5, TimeoutSeconds = 3 };
        configure(probe);
        return probe;
    }

    private static ResourceRequirementsV1 Resources(string cpu, string memory, string memoryLimit = "256Mi") => new()
    {
        Requests = { ["cpu"] = cpu, ["memory"] = memory },
        Limits = { ["memory"] = memoryLimit },
    };
}

/// <summary>
/// A manifest Aspire has no working type for: PodDisruptionBudget and KEDA's ScaledObject have none, and the typed
/// HorizontalPodAutoscaler writes empty fields that the API server rejects (031 research R4).
/// </summary>
internal sealed class Manifest : BaseKubernetesResource
{
    public Manifest(string apiVersion, string kind, string name) : base(apiVersion, kind) => Metadata.Name = name;

    [YamlMember(Alias = "spec")]
    public Dictionary<string, object> Spec { get; } = [];
}
