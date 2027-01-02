using System.Diagnostics;
using System.Text.RegularExpressions;

namespace MicroCommerce.ToolingTests;

/// <summary>
/// The Helm chart that the AppHost publishes (031), and that deploy/k8s keeps up with it (036). Publishing needs no cluster and no container, so this
/// catches an AppHost change that breaks `aspire deploy`. Whether the chart runs is checked by hand (quickstart).
/// </summary>
public class KubernetesChartTests : IAsyncLifetime
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private static readonly string Deploy = Path.GetFullPath("../../../../../../deploy", AppContext.BaseDirectory);

    // Aspire adds these for other hosts. Nothing here reads them.
    private static readonly string[] Unused =
    [
        "NODE_ENV",
        "VITE_OIDC_AUTHORITY", "VITE_OIDC_CLIENT_ID", // Built into the bundle: .env.production.
        "HOST", // The notification service listens on every address.
    ];

    private readonly string _output = Directory.CreateTempSubdirectory("marketplace-chart-").FullName;

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        // bin/<configuration>/<framework>, the same as this test project's.
        var bin = Path.GetRelativePath(Path.GetFullPath("../../..", AppContext.BaseDirectory), AppContext.BaseDirectory);
        var appHost = Path.GetFullPath("../../../../MicroCommerce.AppHost", AppContext.BaseDirectory);
        // Not `dotnet run`: that goes through the Aspire CLI, which only starts the AppHost locally.
        var executable = Path.Combine(appHost, bin, OperatingSystem.IsWindows() ? "MicroCommerce.AppHost.exe" : "MicroCommerce.AppHost");
        using var process = Process.Start(new ProcessStartInfo(executable,
            ["--operation", "publish", "--step", "publish", "--output-path", _output])
        {
            WorkingDirectory = appHost,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;
        var log = await Task.WhenAll(process.StandardOutput.ReadToEndAsync(ct), process.StandardError.ReadToEndAsync(ct));
        await process.WaitForExitAsync(ct);
        process.ExitCode.ShouldBe(0, string.Concat(log));
    }

    // FR-005, FR-007, FR-008
    [Fact]
    public void Inventory_scales_on_load_and_is_probed()
    {
        Read("templates/inventory/inventory.yaml", "templates/inventory/inventory-horizontalpodautoscaler.yaml")
            .ShouldContain("minReplicas: 2");

        var deployment = Read("templates/inventory/deployment.yaml");
        deployment.ShouldNotContain("replicas:");
        deployment.ShouldContain("path: \"/health\"");
        deployment.ShouldContain("maxUnavailable: 0");
    }

    [Fact]
    public void Notifications_scales_on_waiting_work()
    {
        var deployed = ReadDeployed("marketplace/base/notifications/autoscaler.yaml");
        var published = Read("templates/notifications/notifications.yaml", "templates/notifications/notifications-scaledobject.yaml");
        published.ShouldContain("kind: \"ScaledObject\"");

        // The two are written by hand, each in its own way.
        foreach (var setting in (string[])["minReplicaCount", "maxReplicaCount", "stabilizationWindowSeconds", "taskQueue", "queueTypes", "targetQueueSize"])
        {
            Value(published, setting).ShouldBe(Value(deployed, setting), setting);
        }

        Read("templates/notifications/deployment.yaml").ShouldNotContain("replicas:");
        ReadDeployed("marketplace/base/notifications/deployment.yaml").ShouldNotContain("\n  replicas:");

        static string Value(string yaml, string key) => Keys(yaml, $@"{key}: ""?([\w,]+)").Single();
    }

    // 035 FR-006
    [Fact]
    public void The_browsers_telemetry_reaches_the_dashboard()
    {
        var dashboard = Read("templates/k8s-dashboard/service.yaml");
        dashboard.ShouldContain("name: \"k8s-dashboard-service\"");
        dashboard.ShouldContain("port: 18890");
        Read("values.yaml").ShouldContain("k8s-dashboard-service:18890");
    }

    // FR-009
    [Theory]
    [InlineData("postgres")]
    [InlineData("redis")]
    [InlineData("temporal")]
    [InlineData("keycloak")]
    [InlineData("storage")]
    public void Data_is_kept_on_a_persistent_volume(string component)
    {
        var workload = Read($"templates/{component}/statefulset.yaml");

        workload.ShouldContain($"claimName: \"{component}-data\"");
        workload.ShouldNotContain("emptyDir");
    }

    // FR-004
    [Fact]
    public void The_chart_contains_no_secret()
    {
        var secrets = Read("values.yaml").Split("secrets:")[1].Split("\nconfig:")[0];

        secrets.Split('\n').Where(l => l.StartsWith("    ")).ShouldAllBe(l => l.EndsWith("\"\""));
    }

    // 036 FR-002: Argo CD deploys deploy/k8s, which is written by hand. These compare it with the chart, so a
    // change to the AppHost that is missing there fails.
    [Theory]
    [InlineData("cart", "marketplace/base/cart/config.env")]
    [InlineData("catalog", "marketplace/base/catalog/config.env")]
    [InlineData("checkout", "marketplace/base/checkout/config.env")]
    [InlineData("gateway", "marketplace/base/gateway/config.env")]
    [InlineData("inventory", "marketplace/base/inventory/config.env")]
    [InlineData("media", "marketplace/base/media/config.env")]
    [InlineData("notifications", "marketplace/base/notifications/config.env", "marketplace/overlays/dev/notifications.env")]
    [InlineData("payment", "marketplace/base/payment/config.env")]
    [InlineData("web", "marketplace/base/web/config.env")]
    [InlineData("keycloak", "infra/keycloak/config.env")]
    public void Kustomize_sets_what_the_AppHost_sets(string component, params string[] files)
    {
        var expected = Keys(Read($"templates/{component}/config.yaml").Split("\ndata:")[1], @"^  (\w+):").Except(Unused);

        expected.Except(files.SelectMany(f => Keys(ReadDeployed(f), @"^(\w+)="))).ShouldBeEmpty();
    }

    [Fact]
    public void Kustomize_runs_the_images_the_AppHost_runs()
    {
        var expected = Directory.GetFiles(Path.Combine(_output, "templates"), "*.yaml", SearchOption.AllDirectories)
            .SelectMany(f => Keys(File.ReadAllText(f), "image: \"([^{\"]+)\""));
        var deployed = DeployedYaml().SelectMany(y => Keys(y, "image: (.+:.+)$"));

        expected.Except(deployed).ShouldBeEmpty();
    }

    [Fact]
    public void OpenTofu_creates_every_secret_the_pods_need()
    {
        var secrets = File.ReadAllText(Path.Combine(Deploy, "terraform/secrets.tf"));
        var keys = Directory.GetFiles(Path.Combine(_output, "templates"), "secrets.yaml", SearchOption.AllDirectories)
            .SelectMany(f => Keys(File.ReadAllText(f).Split("stringData:")[1], @"^  (\w+):")).Except(Unused);
        var names = DeployedYaml().SelectMany(y => Keys(y, @"secret(?:Key)?Ref: \{ name: ([\w-]+)"));

        keys.Except(Keys(secrets, @"^ +(\w+)\s+= ")).ShouldBeEmpty();
        names.Except(Keys(secrets, @"^      ([\w-]+) = \{")).ShouldBeEmpty();
    }

    public ValueTask DisposeAsync()
    {
        Directory.Delete(_output, recursive: true);
        return ValueTask.CompletedTask;
    }

    private static string ReadDeployed(string file) => File.ReadAllText(Path.Combine(Deploy, "k8s", file));

    private static IEnumerable<string> DeployedYaml() =>
        Directory.GetFiles(Path.Combine(Deploy, "k8s"), "*.yaml", SearchOption.AllDirectories).Select(File.ReadAllText);

    private static IEnumerable<string> Keys(string text, string pattern) =>
        Regex.Matches(text, pattern, RegexOptions.Multiline, Timeout).Select(m => m.Groups[1].Value);

    private string Read(params string[] files) =>
        string.Concat(files.Select(f => Path.Combine(_output, f)).Where(File.Exists).Select(File.ReadAllText));
}
