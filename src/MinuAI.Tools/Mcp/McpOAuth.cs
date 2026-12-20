using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace MinuAI.Tools.Mcp;

public sealed record McpToken(
    string AccessToken, string TokenType, string RefreshToken, long ExpiresAtUnix);

/// <summary>
/// OAuth 2.0 authorization-code + PKCE for MCP over HTTP. Discovery follows the
/// MCP spec: a 401 with resource_metadata, protected-resource metadata, then the
/// authorization-server metadata. Dynamic client registration is used when the
/// server offers it; otherwise a configured client id is required.
/// </summary>
public static class McpOAuth
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly Regex ResourceMetadata = new(
        "resource_metadata=\"?([^\"\\s,]+)\"?", RegexOptions.IgnoreCase);

    public static async Task<(McpToken? Token, string Error)> AuthorizeAsync(
        string resourceUrl, string clientId, Func<string, Task> openBrowser,
        CancellationToken ct)
    {
        if (!Uri.TryCreate(resourceUrl, UriKind.Absolute, out var resource))
            return (null, "oauth_resource_invalid");

        var metadataUrl = await FindResourceMetadataAsync(resource, ct);
        if (metadataUrl is null) return (null, "oauth_metadata_missing");

        var resourceMetadata = await GetJsonAsync(metadataUrl, ct);
        if (resourceMetadata is null) return (null, "oauth_metadata_unreachable");

        var issuer = resourceMetadata["authorization_servers"] is JsonArray servers &&
                     servers.Count > 0
            ? servers[0]?.ToString() ?? ""
            : resource.GetLeftPart(UriPartial.Authority);
        if (issuer.Length == 0) return (null, "oauth_issuer_missing");

        var asMetadata = await FindAuthorizationServerAsync(issuer, ct);
        if (asMetadata is null) return (null, "oauth_as_metadata_missing");

        var authorizeEndpoint = asMetadata["authorization_endpoint"]?.ToString() ?? "";
        var tokenEndpoint = asMetadata["token_endpoint"]?.ToString() ?? "";
        if (authorizeEndpoint.Length == 0 || tokenEndpoint.Length == 0)
            return (null, "oauth_endpoints_missing");

        var (port, redirectUri, listener) = StartCallbackListener();
        try
        {
            if (clientId.Length == 0)
            {
                var registration = asMetadata["registration_endpoint"]?.ToString() ?? "";
                if (registration.Length == 0) return (null, "oauth_client_id_required");
                clientId = await RegisterAsync(registration, redirectUri, ct);
                if (clientId.Length == 0) return (null, "oauth_registration_failed");
            }

            var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
            var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
            var state = Base64Url(RandomNumberGenerator.GetBytes(16));
            var authorizeUrl = authorizeEndpoint +
                (authorizeEndpoint.Contains('?') ? "&" : "?") +
                "response_type=code" +
                "&client_id=" + Uri.EscapeDataString(clientId) +
                "&redirect_uri=" + Uri.EscapeDataString(redirectUri) +
                "&code_challenge=" + Uri.EscapeDataString(challenge) +
                "&code_challenge_method=S256" +
                "&state=" + Uri.EscapeDataString(state) +
                "&resource=" + Uri.EscapeDataString(resourceUrl);

            await openBrowser(authorizeUrl);

            var code = await WaitForCodeAsync(listener, state, ct);
            if (code.Length == 0) return (null, "oauth_callback_timeout");

            var token = await ExchangeAsync(tokenEndpoint, code, redirectUri, clientId,
                verifier, resourceUrl, ct);
            return token is null ? (null, "oauth_token_failed") : (token, "");
        }
        finally
        {
            try { listener.Stop(); listener.Close(); } catch { }
        }
    }

    private static async Task<string?> FindResourceMetadataAsync(Uri resource, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, resource);
            using var response = await Http.SendAsync(request, ct);
            if (response.StatusCode == HttpStatusCode.Unauthorized &&
                response.Headers.TryGetValues("WWW-Authenticate", out var values))
            {
                var header = string.Join(",", values);
                var match = ResourceMetadata.Match(header);
                if (match.Success) return match.Groups[1].Value;
            }
        }
        catch
        {
            // Fall through to the well-known location.
        }

        var origin = resource.GetLeftPart(UriPartial.Authority);
        var candidate = origin + "/.well-known/oauth-protected-resource";
        var json = await GetJsonAsync(candidate, ct);
        return json is null ? null : candidate;
    }

    private static async Task<JsonObject?> FindAuthorizationServerAsync(string issuer, CancellationToken ct)
    {
        var root = issuer.TrimEnd('/');
        foreach (var suffix in new[]
                 {
                     "/.well-known/oauth-authorization-server",
                     "/.well-known/openid-configuration"
                 })
        {
            var json = await GetJsonAsync(root + suffix, ct);
            if (json is not null) return json;
        }
        return null;
    }

    private static async Task<JsonObject?> GetJsonAsync(string url, CancellationToken ct)
    {
        try
        {
            var text = await Http.GetStringAsync(url, ct);
            return JsonNode.Parse(text) as JsonObject;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<string> RegisterAsync(
        string endpoint, string redirectUri, CancellationToken ct)
    {
        try
        {
            var body = new JsonObject
            {
                ["client_name"] = "MinuAI Pro",
                ["redirect_uris"] = new JsonArray(redirectUri),
                ["grant_types"] = new JsonArray("authorization_code", "refresh_token"),
                ["response_types"] = new JsonArray("code"),
                ["token_endpoint_auth_method"] = "none"
            };
            using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            using var response = await Http.PostAsync(endpoint, content, ct);
            if (!response.IsSuccessStatusCode) return "";
            var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)) as JsonObject;
            return json?["client_id"]?.ToString() ?? "";
        }
        catch
        {
            return "";
        }
    }

    private static async Task<McpToken?> ExchangeAsync(
        string endpoint, string code, string redirectUri, string clientId,
        string verifier, string resource, CancellationToken ct)
    {
        try
        {
            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["redirect_uri"] = redirectUri,
                ["client_id"] = clientId,
                ["code_verifier"] = verifier,
                ["resource"] = resource
            });
            using var response = await Http.PostAsync(endpoint, content, ct);
            if (!response.IsSuccessStatusCode) return null;
            var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)) as JsonObject;
            var access = json?["access_token"]?.ToString() ?? "";
            if (access.Length == 0) return null;
            var expires = 0L;
            if (json?["expires_in"] is JsonValue value && value.TryGetValue<int>(out var seconds))
                expires = DateTimeOffset.UtcNow.AddSeconds(seconds).ToUnixTimeSeconds();
            return new McpToken(access, json?["token_type"]?.ToString() ?? "Bearer",
                json?["refresh_token"]?.ToString() ?? "", expires);
        }
        catch
        {
            return null;
        }
    }

    private static (int Port, string RedirectUri, HttpListener Listener) StartCallbackListener()
    {
        var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        return (port, $"http://127.0.0.1:{port}/callback", listener);
    }

    private static async Task<string> WaitForCodeAsync(
        HttpListener listener, string expectedState, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        try
        {
            var contextTask = listener.GetContextAsync();
            var completed = await Task.WhenAny(contextTask,
                Task.Delay(Timeout.Infinite, timeout.Token));
            if (completed != contextTask) return "";
            var context = await contextTask;
            var query = context.Request.QueryString;
            var code = query["code"] ?? "";
            var state = query["state"] ?? "";
            var error = query["error"] ?? "";
            var html = error.Length > 0
                ? "<h1>Authorization failed</h1><p>" + WebUtility.HtmlEncode(error) + "</p>"
                : "<h1>MinuAI Pro is connected</h1><p>You can close this window.</p>";
            var bytes = Encoding.UTF8.GetBytes(
                "<!doctype html><meta charset=\"utf-8\"><body style=\"font-family:Segoe UI;padding:2rem\">" +
                html + "</body>");
            context.Response.ContentType = "text/html; charset=utf-8";
            await context.Response.OutputStream.WriteAsync(bytes, ct);
            context.Response.Close();
            if (error.Length > 0) return "";
            return state == expectedState ? code : "";
        }
        catch
        {
            return "";
        }
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static Task OpenInBrowserAsync(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // The user can copy the URL from the log if no browser opens.
        }
        return Task.CompletedTask;
    }
}
