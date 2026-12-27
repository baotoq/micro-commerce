using Aspire.Hosting.Dotnet;
using Aspire.Hosting.Go;
using Aspire.Hosting.JavaScript;
using Aspire.Hosting.Kubernetes;
using Aspire.Hosting.Kubernetes.Resources;
using YamlDotNet.Serialization;

namespace MicroCommerce.AppHost;

/// <summary>
/// What `aspire deploy` adds to the shared model for a local Kubernetes cluster (031): persistent
/// volumes, probes, autoscaling and the Dapr sidecar. Local runs never call this.
/// </summary>
internal static class KubernetesDeployment
{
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
        IResourceBuilder<DotnetProjectResource> api,
        IResourceBuilder<GoAppResource> notifications,
        IResourceBuilder<ViteAppResource> web,
        IResourceBuilder<PostgresServerResource> postgres,
        IResourceBuilder<RedisResource> redis,
        IResourceBuilder<ContainerResource> temporal,
        IResourceBuilder<KeycloakResource> keycloak,
        string databaseName)
    {
        var k8s = builder.AddKubernetesEnvironment("k8s")
            .WithHelm(helm => helm.WithNamespace("marketplace").WithReleaseName("marketplace").WithChartName("marketplace"));
        EndpointReference? telemetry = null;
        k8s.WithDashboard(dashboard => telemetry = dashboard.GetEndpoint("otlp-http"));

        // The registry that Terraform starts next to the cluster. Only `aspire deploy` pushes there: Argo CD
        // deploys deploy/k8s with images from GHCR (036).
#pragma warning disable ASPIRECOMPUTE003 // Container registries are experimental
        var registry = builder.AddContainerRegistry("registry", "localhost:5001");
        api.WithContainerRegistry(registry);
        notifications.WithContainerRegistry(registry);
        web.WithContainerRegistry(registry);
#pragma warning restore ASPIRECOMPUTE003

        postgres.WithPersistentVolume(k8s.AddPersistentVolume("postgres-data").WithCapacity("2Gi"))
            .WithEnvironment("POSTGRES_DB", databaseName)
            .PublishAsKubernetesService(k => Container(k).ReadinessProbe = Probe(p => p.Exec = new() { Command = { "pg_isready", "-U", "postgres" } }));
        redis.WithPersistentVolume(k8s.AddPersistentVolume("redis-data").WithCapacity("1Gi"))
            .PublishAsKubernetesService(k => Container(k).ReadinessProbe = TcpProbe(6379));
        temporal.WithPersistentVolume(k8s.AddPersistentVolume("temporal-data").WithCapacity("1Gi"))
            .PublishAsKubernetesService(k => Container(k).ReadinessProbe = TcpProbe(7233));
        var storage = builder.CreateResourceBuilder(builder.Resources.OfType<ContainerResource>().Single(r => r.Name == "storage"));
        storage.WithPersistentVolume(k8s.AddPersistentVolume("storage-data").WithCapacity("2Gi"), "/data");

        ConfigureKeycloak(keycloak.WithPersistentVolume(k8s.AddPersistentVolume("keycloak-data").WithCapacity("1Gi")), builder.AppHostDirectory);
        ConfigureApi(api);
        ConfigureNotifications(notifications);
        ConfigureWeb(web, api, notifications, telemetry!);
    }

    private static void ConfigureKeycloak(IResourceBuilder<KeycloakResource> keycloak, string appHostDirectory) => keycloak
        // Tokens always carry the browser's address as issuer; the API fetches the keys over the cluster address.
        .WithEnvironment("KC_HOSTNAME", KeycloakPublicUrl)
        .WithEnvironment("KC_HOSTNAME_BACKCHANNEL_DYNAMIC", "true")
        .WithEnvironment("KC_HTTP_ENABLED", "true")
        .PublishAsKubernetesService(k =>
        {
            AddConfigMap(k, "keycloak-realms", "realms", "/opt/keycloak/data/import", Directory
                .GetFiles(Path.Combine(appHostDirectory, "../../deploy/k8s/infra/keycloak/realms"), "*.json")
                .ToDictionary(f => Path.GetFileName(f), File.ReadAllText));
            Container(k).ReadinessProbe = HttpProbe("/health/ready", 9000);
            ExposeOnNode(k, KeycloakNodePort);
        });

    private static void ConfigureApi(IResourceBuilder<DotnetProjectResource> api) => api
        // The cluster runs the API in Production, so what Development turns on by itself is named here.
        .WithEnvironment("Database__MigrateOnStartup", "true")
        .WithEnvironment("HealthEndpoints__Enabled", "true")
        .WithEnvironment("SimulatedProvider__Enabled", "true")
        .WithEnvironment("Authentication__Schemes__Bearer__RequireHttpsMetadata", "false")
        // Losing Product images must not take browsing down with it.
        .WithEnvironment("Aspire__Azure__Storage__Blobs__DisableHealthChecks", "true")
        .PublishAsKubernetesService(k =>
        {
            var container = Container(k);
            AddServiceProbes(container);
            container.Resources = Resources(cpu: "250m", memory: "256Mi", memoryLimit: "768Mi");

            AddDaprSidecar(k, "apiservice", receivesEvents: false);
            RunSeveralCopies(k);
            // Load, not the chart, decides the number of copies: a redeploy must not reset it.
            ((Deployment)k.Workload!).Spec.Replicas = null;
            k.AdditionalResources.Add(new Manifest("autoscaling/v2", "HorizontalPodAutoscaler", container.Name)
            {
                Spec =
                {
                    ["scaleTargetRef"] = new { apiVersion = "apps/v1", kind = "Deployment", name = k.Workload!.Metadata.Name },
                    ["minReplicas"] = 2,
                    ["maxReplicas"] = 6,
                    // Only the API's container: the Dapr sidecar's CPU says nothing about load.
                    ["metrics"] = new[]
                    {
                        new
                        {
                            type = "ContainerResource",
                            containerResource = new { name = "cpu", container = container.Name, target = new { type = "Utilization", averageUtilization = 70 } },
                        },
                    },
                    // The default of 5 minutes makes scaling down hard to watch.
                    ["behavior"] = new { scaleDown = new { stabilizationWindowSeconds = 60 } },
                },
            });
        });

    private static void ConfigureNotifications(IResourceBuilder<GoAppResource> notifications) => notifications
        // Where the links in the emails go.
        .WithEnvironment("WEB_URL", WebPublicUrl)
        .PublishAsKubernetesService(k =>
        {
            var container = Container(k);
            AddServiceProbes(container);
            container.Resources = Resources(cpu: "50m", memory: "64Mi");

            AddDaprSidecar(k, "notifications", receivesEvents: true);
            RunSeveralCopies(k);
        });

    private static void ConfigureWeb(
        IResourceBuilder<ViteAppResource> web, IResourceBuilder<DotnetProjectResource> api,
        IResourceBuilder<GoAppResource> notifications, EndpointReference telemetry) => web
        .PublishAsStaticWebsite("/api", api)
        // More specific than /api, so it wins.
        .WithEnvironment("REVERSEPROXY__ROUTES__notifications__CLUSTERID", "notifications")
        .WithEnvironment("REVERSEPROXY__ROUTES__notifications__MATCH__PATH", "/api/notifications/{**catch-all}")
        .WithEnvironment("REVERSEPROXY__CLUSTERS__notifications__DESTINATIONS__destination1__ADDRESS", notifications.GetEndpoint("http"))
        // The home page shows whether the API is up. Vite's dev server proxies this path too.
        .WithEnvironment("REVERSEPROXY__ROUTES__health__CLUSTERID", "api")
        .WithEnvironment("REVERSEPROXY__ROUTES__health__MATCH__PATH", "/health")
        // The browser's telemetry (035). The dashboard takes it over plain HTTP inside the cluster.
        .WithEnvironment("REVERSEPROXY__ROUTES__otlp__CLUSTERID", "otlp")
        .WithEnvironment("REVERSEPROXY__ROUTES__otlp__MATCH__PATH", "/otlp/{**path}")
        .WithEnvironment("REVERSEPROXY__ROUTES__otlp__MATCH__METHODS__0", "POST")
        .WithEnvironment("REVERSEPROXY__ROUTES__otlp__TRANSFORMS__0__PathRemovePrefix", "/otlp")
        .WithEnvironment("REVERSEPROXY__CLUSTERS__otlp__DESTINATIONS__dashboard__ADDRESS", telemetry)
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
            ExposeOnNode(k, WebNodePort);
        });

    /// <summary>
    /// daprd as a native sidecar: it starts before the service and stops after it. Only pub/sub is used, so the
    /// Dapr control plane isn't needed. A service that receives events checks the token that daprd sends.
    /// </summary>
    private static void AddDaprSidecar(KubernetesResource k, string appId, bool receivesEvents)
    {
        var sidecar = new ContainerV1
        {
            Name = "daprd",
            Image = DaprImage,
            RestartPolicy = "Always",
            Command = { "/daprd" },
            Args =
            {
                "--app-id", appId, "--app-port", "8080", "--resources-path", "/components",
                "--placement-host-address", "", "--scheduler-host-address", "",
            },
            Env =
            {
                new() { Name = "REDIS_PASSWORD", ValueFrom = new() { SecretKeyRef = new() { Name = "redis-secrets", Key = "REDIS_PASSWORD" } } },
            },
            Resources = Resources(cpu: "50m", memory: "64Mi"),
        };
        if (receivesEvents)
            sidecar.Env.Add(new() { Name = "APP_API_TOKEN", ValueFrom = new() { SecretKeyRef = new() { Name = $"{appId}-secrets", Key = "APP_API_TOKEN" } } });
        k.Workload!.PodTemplate.Spec.InitContainers.Add(sidecar);
        AddConfigMap(k, $"{appId}-dapr-components", "components", "/components", new() { ["pubsub.yaml"] = PubSubComponent }, sidecar);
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

    private static ContainerV1 Container(KubernetesResource k) => k.Workload!.PodTemplate.Spec.Containers.Single();

    private static void AddServiceProbes(ContainerV1 container)
    {
        const string alive = "/alive";
        container.StartupProbe = HttpProbe(alive, 8080, period: 2, failures: 60);
        container.LivenessProbe = HttpProbe(alive, 8080, period: 10, failures: 3);
        container.ReadinessProbe = HttpProbe("/health", 8080, period: 5, failures: 2);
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
/// A manifest Aspire has no working type for: PodDisruptionBudget has none, and the typed
/// HorizontalPodAutoscaler writes empty fields that the API server rejects (031 research R4).
/// </summary>
internal sealed class Manifest : BaseKubernetesResource
{
    public Manifest(string apiVersion, string kind, string name) : base(apiVersion, kind) => Metadata.Name = name;

    [YamlMember(Alias = "spec")]
    public Dictionary<string, object> Spec { get; } = [];
}
