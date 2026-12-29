using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;

namespace MicroCommerce.E2ETests;

/// <summary>
/// Runs the browser tests written in TypeScript (<c>src/aspire/e2e</c>) with Playwright's own runner, against the shop that
/// the fixture started. They get its addresses and passwords through environment variables. <c>pnpm ui</c> in that folder
/// comes here too, with <c>PLAYWRIGHT_ARGS=--ui</c>: the shop then runs until the window of UI mode is closed.
/// </summary>
public partial class TypeScriptTests(ShopFixture fixture)
{
    private static readonly string Folder = Path.GetFullPath("../../../../e2e", AppContext.BaseDirectory);

    // Where the evidence of a failed test ends up, and how Playwright's output names the place that it comes from.
    private static readonly string KeptEvidence = Path.Combine(ShopFixture.EvidenceDirectory, "typescript");

    [Fact]
    public async Task The_browser_tests_in_TypeScript_pass()
    {
        var ct = TestContext.Current.CancellationToken;
        var accountPassword = ShopFixture.NewSecret();
        string[] secrets = [fixture.BuyerPassword, fixture.AdminPassword, fixture.KeycloakAdminPassword, accountPassword];
        // Outside the folder that CI uploads, because Playwright's traces hold tokens and passwords until they are redacted.
        var unredacted = Directory.CreateTempSubdirectory("e2e-typescript-").FullName;
        try
        {
            var environment = new Dictionary<string, string>
            {
                ["SHOP_WEB_URL"] = fixture.WebUrl,
                ["SHOP_KEYCLOAK_URL"] = fixture.KeycloakUrl,
                ["SHOP_MAILPIT_URL"] = fixture.App.GetEndpoint("mailpit", "http").GetLeftPart(UriPartial.Authority),
                ["SHOP_ADMIN_PASSWORD"] = fixture.AdminPassword,
                ["SHOP_KEYCLOAK_ADMIN_PASSWORD"] = fixture.KeycloakAdminPassword,
                ["SHOP_ACCOUNT_PASSWORD"] = accountPassword,
                ["NODE_EXTRA_CA_CERTS"] = await WriteDeveloperCertificatesAsync(unredacted, ct),
            };

            // Both do nothing when it is already there. This Playwright can be another version than the one for .NET.
            await PnpmAsync(["install", "--frozen-lockfile"], [], [], ct);
            await PnpmAsync(["exec", "playwright", "install", "chromium"], [], [], ct);

            var evidence = Path.Combine(unredacted, "evidence");
            var options = Environment.GetEnvironmentVariable("PLAYWRIGHT_ARGS")?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? [];
            try
            {
                await PnpmAsync(["exec", "playwright", "test", "--output", evidence, .. options], environment, secrets, ct);
            }
            finally
            {
                KeepEvidence(evidence, secrets);
            }
        }
        finally
        {
            Directory.Delete(unredacted, recursive: true);
        }
    }

    [GeneratedRegex(@"\S*e2e-typescript-\w+[/\\]evidence", RegexOptions.None, matchTimeoutMilliseconds: 10_000)]
    private static partial Regex EvidencePath();

    /// <summary>Keycloak may use the development certificate, which .NET and the browser trust and Node.js doesn't.</summary>
    private async Task<string> WriteDeveloperCertificatesAsync(string folder, CancellationToken ct)
    {
        var path = Path.Combine(folder, "developer-certificates.pem");
#pragma warning disable ASPIRECERTIFICATES001 // IDeveloperCertificateService is experimental
        var certificates = fixture.App.Services.GetRequiredService<IDeveloperCertificateService>().Certificates;
#pragma warning restore ASPIRECERTIFICATES001
        await File.WriteAllLinesAsync(path, certificates.Select(certificate => certificate.ExportCertificatePem()), ct);
        return path;
    }

    private static void KeepEvidence(string evidence, string[] secrets)
    {
        if (!Directory.Exists(evidence)) return;

        TraceRedactor.RedactFolder(evidence, secrets);
        foreach (var file in Directory.EnumerateFiles(evidence, "*", SearchOption.AllDirectories))
        {
            var kept = Path.Combine(KeptEvidence, Path.GetRelativePath(evidence, file));
            Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
            File.Copy(file, kept, overwrite: true);
        }
    }

    /// <summary>Runs pnpm in the folder of the tests, and fails with what it wrote when it fails.</summary>
    private static async Task PnpmAsync(string[] arguments, Dictionary<string, string> environment, string[] secrets, CancellationToken ct)
    {
        var start = new ProcessStartInfo("pnpm", arguments)
        {
            WorkingDirectory = Folder,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var (name, value) in environment) start.Environment[name] = value;

        var output = new StringBuilder();
        using var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, line) => Append(line.Data);
        process.ErrorDataReceived += (_, line) => Append(line.Data);
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await process.WaitForExitAsync(ct);
        }
        finally
        {
            // Stopped halfway: the browsers have to go too.
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }

        process.ExitCode.ShouldBe(0, $"pnpm {string.Join(' ', arguments)}\n{output}");

        void Append(string? line)
        {
            if (line is null) return;
            // Standard output and error arrive on threads of their own.
            lock (output) output.AppendLine(EvidencePath().Replace(TraceRedactor.Redact(line, secrets), KeptEvidence));
        }
    }
}
