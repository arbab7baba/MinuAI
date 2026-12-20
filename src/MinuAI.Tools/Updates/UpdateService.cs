using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace MinuAI.Tools.Updates;

public sealed record UpdateCheck(
    bool Ok,
    string Error,
    string Version,
    string Url,
    string Sha256,
    bool Available);

/// <summary>
/// Verifies a signed update manifest and downloads the installer only when its
/// SHA-256 matches. Nothing is executed automatically.
///
/// Manifest: {"version":"1.1.0","url":"https://…/MinuAI-Setup.exe",
///            "sha256":"&lt;hex&gt;","signature":"&lt;base64 RSA-SHA256&gt;"}
/// Signature covers UTF-8 "version\nurl\nsha256" (sha256 lower-case).
/// </summary>
public sealed class UpdateService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    public static string Payload(string version, string url, string sha256) =>
        version + "\n" + url + "\n" + sha256.ToLowerInvariant();

    public async Task<UpdateCheck> CheckAsync(
        string feedUrl, string publicKey, string currentVersion, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(feedUrl))
            return Fail("update_feed_missing");
        if (!TryHttp(feedUrl, out var feed))
            return Fail("update_feed_invalid");

        string text;
        try
        {
            text = await Http.GetStringAsync(feed, ct);
        }
        catch (Exception ex)
        {
            return Fail("update_feed_unreachable: " + ex.Message);
        }

        JsonObject? manifest;
        try { manifest = JsonNode.Parse(text) as JsonObject; }
        catch { manifest = null; }
        if (manifest is null) return Fail("update_manifest_invalid");

        var version = manifest["version"]?.ToString().Trim() ?? "";
        var url = manifest["url"]?.ToString().Trim() ?? "";
        var sha256 = (manifest["sha256"]?.ToString() ?? "").Trim().ToLowerInvariant();
        var signature = manifest["signature"]?.ToString() ?? "";
        if (version.Length == 0 || url.Length == 0 || sha256.Length != 64 || signature.Length == 0)
            return Fail("update_manifest_invalid");
        if (!TryHttp(url, out _))
            return Fail("update_url_invalid");

        if (!Verify(publicKey, Payload(version, url, sha256), signature))
            return Fail("update_signature_invalid");

        return new UpdateCheck(true, "", version, url, sha256,
            IsNewer(version, currentVersion));
    }

    public async Task<(bool Ok, string Path, string Error)> DownloadAsync(
        string url, string sha256, CancellationToken ct)
    {
        if (!TryHttp(url, out var uri))
            return (false, "", "update_url_invalid");
        if (sha256.Length != 64)
            return (false, "", "update_hash_invalid");

        var directory = Path.Combine(Path.GetTempPath(), "MinuAI-update");
        Directory.CreateDirectory(directory);
        var name = Path.GetFileName(uri.LocalPath);
        if (string.IsNullOrWhiteSpace(name)) name = "MinuAI-Setup.exe";
        foreach (var invalid in Path.GetInvalidFileNameChars())
            name = name.Replace(invalid, '-');
        var path = Path.Combine(directory, name);

        try
        {
            using var response = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode)
                return (false, "", "update_download_http_" + (int)response.StatusCode);
            await using (var file = File.Create(path))
                await response.Content.CopyToAsync(file, ct);
        }
        catch (Exception ex)
        {
            return (false, "", "update_download_failed: " + ex.Message);
        }

        string actual;
        await using (var stream = File.OpenRead(path))
            actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct));
        if (!string.Equals(actual, sha256, StringComparison.OrdinalIgnoreCase))
        {
            try { File.Delete(path); } catch { }
            return (false, "", "update_hash_mismatch");
        }
        return (true, path, "");
    }

    private static bool Verify(string publicKey, string payload, string signature)
    {
        if (string.IsNullOrWhiteSpace(publicKey)) return false;
        try
        {
            using var rsa = RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey.Trim()), out _);
            return rsa.VerifyData(
                Encoding.UTF8.GetBytes(payload),
                Convert.FromBase64String(signature),
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsNewer(string candidate, string current)
    {
        if (!Version.TryParse(candidate, out var next)) return false;
        if (!Version.TryParse(current, out var now)) return false;
        return next > now;
    }

    private static bool TryHttp(string value, out Uri uri)
    {
        uri = null!;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var parsed)) return false;
        if (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps) return false;
        uri = parsed;
        return true;
    }

    private static UpdateCheck Fail(string error) =>
        new(false, error, "", "", "", false);
}
