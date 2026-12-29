using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace MicroCommerce.E2ETests;

/// <summary>
/// Removes bearer tokens and passwords from Playwright's traces and texts before they are kept (research R6, constitution IV).
/// A trace records every request's headers and bodies, so it holds the web app's access, ID and refresh tokens. One that
/// records a sign-in also holds the password.
/// </summary>
public static partial class TraceRedactor
{
    public const string Replacement = "REDACTED";

    // Throws on bytes that aren't text, so screenshots are left alone.
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    [GeneratedRegex(@"eyJ[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]*", RegexOptions.None, matchTimeoutMilliseconds: 10_000)]
    private static partial Regex Jwt();

    /// <summary>Replaces every JWT, and every one of the <paramref name="secrets"/>.</summary>
    public static string Redact(string text, IReadOnlyCollection<string> secrets) =>
        secrets.Aggregate(Jwt().Replace(text, Replacement), (redacted, secret) => redacted.Replace(secret, Replacement, StringComparison.Ordinal));

    /// <summary>Rewrites the zip in place, without JWTs and <paramref name="secrets"/>.</summary>
    public static void RedactZip(string zipPath, IReadOnlyCollection<string> secrets)
    {
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Update);
        foreach (var entry in zip.Entries.ToList())
        {
            using var stream = entry.Open();
            Redact(stream, secrets);
        }
    }

    /// <summary>Rewrites every file in the folder in place: the traces, and the texts next to them, such as a page's content.</summary>
    public static void RedactFolder(string folder, IReadOnlyCollection<string> secrets)
    {
        foreach (var path in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            if (Path.GetExtension(path) == ".zip")
            {
                RedactZip(path, secrets);
                continue;
            }

            using var stream = File.Open(path, FileMode.Open, FileAccess.ReadWrite);
            Redact(stream, secrets);
        }
    }

    private static void Redact(Stream stream, IReadOnlyCollection<string> secrets)
    {
        if (ReadText(stream) is not { } text) return;

        var redacted = Redact(text, secrets);
        if (redacted == text) return;

        stream.SetLength(0);
        stream.Write(StrictUtf8.GetBytes(redacted));
    }

    private static string? ReadText(Stream stream)
    {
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
