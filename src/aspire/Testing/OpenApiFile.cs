using System.Runtime.CompilerServices;

namespace MicroCommerce.Testing;

/// <summary>
/// The openapi.yaml in a service's folder, which describes its HTTP API to whoever calls it. It is written from the running
/// service: set UPDATE_OPENAPI=1 to write it again after a change.
/// </summary>
public static class OpenApiFile
{
    /// <summary>Compares the service's document with the file two folders above the calling test's.</summary>
    public static async Task ShouldBeUpToDateAsync(HttpClient client, CancellationToken ct, [CallerFilePath] string test = "")
    {
        var path = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(test)!, "..", "openapi.yaml"));
        var served = (await client.GetStringAsync("/openapi/v1.yaml", ct)).TrimEnd() + "\n";
        if (Environment.GetEnvironmentVariable("UPDATE_OPENAPI") == "1") await File.WriteAllTextAsync(path, served, ct);

        var committed = File.Exists(path) ? await File.ReadAllTextAsync(path, ct) : "";
        committed.ShouldBe(served, $"{path} no longer describes the service. Run this test with UPDATE_OPENAPI=1 and commit the file.");
    }
}
