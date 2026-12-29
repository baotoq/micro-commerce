using System.IO.Compression;
using System.Text;
using MicroCommerce.E2ETests;

namespace MicroCommerce.ToolingTests;

/// <summary>
/// The e2e suite's traces are kept without tokens (003 research R6). It is tested here because every test in
/// the e2e project starts the whole shop first.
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
            TraceRedactor.RedactZip(path, []);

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

    [Fact]
    public void Passwords_and_tokens_are_removed_from_every_trace_and_text_in_a_folder()
    {
        // Arrange
        const string password = "0123456789ABCDEF";
        var folder = Directory.CreateTempSubdirectory("trace-redactor-").FullName;
        var test = Directory.CreateDirectory(Path.Combine(folder, "a-failed-test")).FullName;
        var trace = Path.Combine(test, "trace.zip");
        var page = Path.Combine(test, "error-context.md");
        using (var zip = ZipFile.Open(trace, ZipArchiveMode.Create))
        {
            Add(zip, "0-trace.trace", Encoding.UTF8.GetBytes($$"""{"method":"fill","params":{"value":"{{password}}"} }"""));
        }

        File.WriteAllText(page, $"textbox \"Password\": {password}, token {Jwt}");

        try
        {
            // Act
            TraceRedactor.RedactFolder(folder, [password]);

            // Assert
            using var zip = ZipFile.OpenRead(trace);
            Encoding.UTF8.GetString(Read(zip, "0-trace.trace")).ShouldBe("""{"method":"fill","params":{"value":"REDACTED"} }""");
            File.ReadAllText(page).ShouldBe("textbox \"Password\": REDACTED, token REDACTED");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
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
