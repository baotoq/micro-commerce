using System.IO.Compression;
using System.Text;
using MicroCommerce.E2ETests;

namespace MicroCommerce.UnitTests.Infrastructure;

/// <summary>
/// The e2e suite's traces are kept without tokens (003 research R6). It is tested here because every test in
/// the e2e project starts the whole Marketplace first.
/// </summary>
public class TraceRedactorTests
{
    // Shaped like a JWT, and made here so that no token, even a fake one, is in the source.
    private static readonly string Jwt = string.Join('.', new[] { """{"alg":"RS256"}""", """{"sub":"123"}""", "signature" }
        .Select(part => Convert.ToBase64String(Encoding.UTF8.GetBytes(part)).TrimEnd('=')));

    [Fact]
    public void Tokens_are_removed_from_headers_and_bodies_and_the_rest_is_kept()
    {
        // Arrange
        byte[] screenshot = [0x89, 0x50, 0x4E, 0x47, 0xFF, 0xFE, .. Encoding.ASCII.GetBytes(Jwt)];
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            Add(zip, "0-trace.network", Encoding.UTF8.GetBytes($$"""{"name":"authorization","value":"Bearer {{Jwt}}"} Lê Lợi"""));
            Add(zip, "resources/body.json", Encoding.UTF8.GetBytes($$"""{"access_token":"{{Jwt}}","id_token":"{{Jwt}}","expires_in":300}"""));
            Add(zip, "resources/page.png", screenshot);
        }

        try
        {
            // Act
            TraceRedactor.Redact(path);

            // Assert
            using var zip = ZipFile.OpenRead(path);
            Encoding.UTF8.GetString(Read(zip, "0-trace.network")).ShouldBe("""{"name":"authorization","value":"Bearer REDACTED"} Lê Lợi""");
            Encoding.UTF8.GetString(Read(zip, "resources/body.json")).ShouldBe("""{"access_token":"REDACTED","id_token":"REDACTED","expires_in":300}""");
            Read(zip, "resources/page.png").ShouldBe(screenshot);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void Add(ZipArchive zip, string name, byte[] content)
    {
        using var stream = zip.CreateEntry(name).Open();
        stream.Write(content);
    }

    private static byte[] Read(ZipArchive zip, string name)
    {
        using var stream = zip.GetEntry(name)!.Open();
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}
