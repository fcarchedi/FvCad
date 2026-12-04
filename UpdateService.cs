using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace FvCad;

internal sealed record AvailableUpdate(Version Version, Uri ReleaseUri, Uri? AssetUri, string? Digest);

internal static class UpdateService
{
    private const long MaxDownloadSize = 512L * 1024 * 1024;
    private const string AssetName = "FvCad-Publish-win-x64.zip";
    private static readonly HttpClient Client = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("FvCad-Update-Checker");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static bool IsSingleFile =>
#if SINGLE_FILE_PUBLISH
        true;
#else
        false;
#endif

    public static async Task<AvailableUpdate?> CheckAsync(CancellationToken cancellationToken)
    {
        using var response = await Client.GetAsync(
            "https://api.github.com/repos/fcarchedi/FvCad/releases/latest", cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        return ParseRelease(json.RootElement, AppVersion.Current);
    }

    internal static AvailableUpdate? ParseRelease(JsonElement release, Version currentVersion)
    {
        var tag = release.GetProperty("tag_name").GetString();
        if (!TryParseVersion(tag, out var version))
        {
            throw new InvalidDataException("La versione della release GitHub non è valida.");
        }

        if (version <= new Version(currentVersion.Major, currentVersion.Minor, currentVersion.Build))
        {
            return null;
        }

        var releaseUri = new Uri($"https://github.com/fcarchedi/FvCad/releases/tag/{Uri.EscapeDataString(tag!)}");
        foreach (var asset in release.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != AssetName)
            {
                continue;
            }

            var url = asset.GetProperty("browser_download_url").GetString();
            if (!Uri.TryCreate(url, UriKind.Absolute, out var assetUri) ||
                assetUri.Scheme != Uri.UriSchemeHttps ||
                !assetUri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
                assetUri.AbsolutePath != $"/fcarchedi/FvCad/releases/download/{Uri.EscapeDataString(tag!)}/{AssetName}")
            {
                throw new InvalidDataException("Indirizzo dell'aggiornamento non valido.");
            }

            var digest = asset.TryGetProperty("digest", out var value) ? value.GetString() : null;
            return new AvailableUpdate(version, releaseUri, assetUri, digest);
        }

        return new AvailableUpdate(version, releaseUri, null, null);
    }

    private static bool TryParseVersion(string? tag, out Version version)
    {
        version = new Version(0, 0, 0);
        if (tag is null)
        {
            return false;
        }

        var text = tag.StartsWith('v') ? tag[1..] : tag;
        if (!Version.TryParse(text, out var parsed) || parsed.Build < 0 || parsed.Revision >= 0)
        {
            return false;
        }

        version = parsed;
        return true;
    }

    public static async Task<string> DownloadAsync(AvailableUpdate update)
    {
        if (update.AssetUri is null || update.Digest is null ||
            !update.Digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ||
            update.Digest.Length != 71)
        {
            throw new InvalidDataException("La release non contiene un aggiornamento Publish verificabile.");
        }

        var directory = Path.Combine(Path.GetTempPath(), "FvCad-updates", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var completed = false;
        try
        {
            var archivePath = Path.Combine(directory, AssetName);
            using var response = await Client.GetAsync(update.AssetUri, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > MaxDownloadSize)
            {
                throw new InvalidDataException("L'aggiornamento è troppo grande.");
            }

            await using (var input = await response.Content.ReadAsStreamAsync())
            await using (var output = new FileStream(archivePath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            {
                var buffer = new byte[81920];
                long total = 0;
                int count;
                while ((count = await input.ReadAsync(buffer)) > 0)
                {
                    total += count;
                    if (total > MaxDownloadSize)
                    {
                        throw new InvalidDataException("L'aggiornamento è troppo grande.");
                    }

                    await output.WriteAsync(buffer.AsMemory(0, count));
                }
            }

            await using (var archive = File.OpenRead(archivePath))
            {
                var digest = Convert.ToHexString(await SHA256.HashDataAsync(archive));
                if (!digest.Equals(update.Digest[7..], StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("La verifica SHA-256 dell'aggiornamento è fallita.");
                }
            }

            var executableName = $"FvCad - {update.Version}.exe";
            var executablePath = Path.Combine(directory, executableName);
            using (var archive = ZipFile.OpenRead(archivePath))
            {
                var entries = archive.Entries.Where(entry => !entry.FullName.EndsWith('/')).ToArray();
                if (entries.Length != 1 || entries[0].FullName != $"publish/{executableName}" ||
                    entries[0].Length <= 0 || entries[0].Length > MaxDownloadSize)
                {
                    throw new InvalidDataException("Il contenuto dell'aggiornamento non è valido.");
                }

                entries[0].ExtractToFile(executablePath);
            }

            File.Delete(archivePath);
            completed = true;
            return executablePath;
        }
        finally
        {
            if (!completed)
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    public static void OpenRelease(Uri uri) =>
        Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
}
