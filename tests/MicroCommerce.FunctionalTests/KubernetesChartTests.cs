using System.Diagnostics;

namespace MicroCommerce.FunctionalTests;

/// <summary>
/// The Helm chart that the AppHost publishes (031). Publishing needs no cluster and no container, so this
/// catches an AppHost change that breaks `aspire deploy`. Whether the chart runs is checked by hand (quickstart).
/// </summary>
public class KubernetesChartTests : IAsyncLifetime
{
    private readonly string _output = Directory.CreateTempSubdirectory("marketplace-chart-").FullName;

    public async ValueTask InitializeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        // bin/<configuration>/<framework>, the same as this test project's.
        var bin = Path.GetRelativePath(Path.GetFullPath("../../..", AppContext.BaseDirectory), AppContext.BaseDirectory);
        var appHost = Path.GetFullPath("../../../../../src/MicroCommerce.AppHost", AppContext.BaseDirectory);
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
    public void The_api_scales_on_load_and_is_probed()
    {
        Read("templates/apiservice/apiservice.yaml", "templates/apiservice/apiservice-horizontalpodautoscaler.yaml")
            .ShouldContain("minReplicas: 2");

        var deployment = Read("templates/apiservice/deployment.yaml");
        deployment.ShouldNotContain("replicas:");
        deployment.ShouldContain("path: \"/health\"");
        deployment.ShouldContain("name: \"daprd\"");
        deployment.ShouldContain("maxUnavailable: 0");
    }

    // 035 FR-006
    [Fact]
    public void The_browsers_telemetry_reaches_the_dashboard()
    {
        // The address in KubernetesDeployment.cs is written out, so a renamed or moved dashboard shows here.
        var dashboard = Read("templates/k8s-dashboard/service.yaml");
        dashboard.ShouldContain("name: \"k8s-dashboard-service\"");
        dashboard.ShouldContain("port: 18890");
        Read("values.yaml").ShouldContain("http://k8s-dashboard-service:18890");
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

    public ValueTask DisposeAsync()
    {
        Directory.Delete(_output, recursive: true);
        return ValueTask.CompletedTask;
    }

    private string Read(params string[] files) =>
        string.Concat(files.Select(f => Path.Combine(_output, f)).Where(File.Exists).Select(File.ReadAllText));
}
