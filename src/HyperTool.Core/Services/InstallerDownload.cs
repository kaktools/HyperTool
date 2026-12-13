using System.Net.Http;
using System.Security.Cryptography;

namespace HyperTool.Services;

public static class InstallerDownload
{
    private static readonly HttpClient Client = new();

    internal static bool IsValidDigest(string? digest) =>
        digest is { Length: 71 } && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)
        && digest.AsSpan(7).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0;

    internal static bool IsValidAsset(string name, string url) =>
        name.Length > 4 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
        && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
        && uri.IsDefaultPort && uri.Host == "github.com" && uri.UserInfo.Length == 0
        && uri.AbsolutePath.Contains("/releases/download/", StringComparison.Ordinal)
        && Path.GetFileName(uri.LocalPath) == name;

    public static async Task<string> FetchAsync(string url, string name, string? digest, CancellationToken token)
    {
        if (!IsValidAsset(name, url) || !IsValidDigest(digest))
            throw new InvalidDataException("Installer oder SHA-256-Prüfsumme fehlt oder ist ungültig.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        using var response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        var directory = Directory.CreateTempSubdirectory("HyperTool-");
        var target = Path.Combine(directory.FullName, name);
        try
        {
            await using var file = new FileStream(target, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, true);
            await response.Content.CopyToAsync(file, timeout.Token);
            file.Position = 0;
            await VerifyAsync(file, digest!, timeout.Token);
            return target;
        }
        catch
        {
            File.Delete(target);
            directory.Delete();
            throw;
        }
    }

    internal static async Task VerifyAsync(Stream file, string digest, CancellationToken token)
    {
        var hash = await SHA256.HashDataAsync(file, token);
        if (!string.Equals("sha256:" + Convert.ToHexString(hash), digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("SHA-256-Prüfsumme stimmt nicht mit dem Release überein.");
    }
}
