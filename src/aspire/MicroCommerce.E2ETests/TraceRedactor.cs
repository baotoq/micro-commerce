using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace MicroCommerce.E2ETests;

/// <summary>
/// Removes bearer tokens from a Playwright trace before it is kept (research R6, constitution IV). A trace
/// records every request's headers and bodies, so it holds the web app's access, ID and refresh tokens.
/// </summary>
public static partial class TraceRedactor
{
    public const string Replacement = "REDACTED";

    // Throws on bytes that aren't text, so screenshots are left alone.
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    [GeneratedRegex(@"eyJ[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]*", RegexOptions.None, matchTimeoutMilliseconds: 10_000)]
    private static partial Regex Jwt();

    /// <summary>Rewrites the zip in place, with every JWT replaced.</summary>
    public static void Redact(string zipPath)
    {
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Update);
        foreach (var entry in zip.Entries.ToList())
        {
            if (ReadText(entry) is not { } text) continue;

            var redacted = Jwt().Replace(text, Replacement);
            if (redacted == text) continue;

            using var stream = entry.Open();
            stream.SetLength(0);
            stream.Write(StrictUtf8.GetBytes(redacted));
        }
    }

    private static string? ReadText(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        try
        {
            return StrictUtf8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }
}
