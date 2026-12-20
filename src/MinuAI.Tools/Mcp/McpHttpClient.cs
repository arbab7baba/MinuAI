using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace MinuAI.Tools.Mcp;

/// <summary>
/// MCP over streamable HTTP: JSON-RPC 2.0 posted to one endpoint. The server
/// may answer with JSON or with an SSE stream; both shapes are accepted, and
/// the Mcp-Session-Id header is carried across requests when the server sends it.
/// </summary>
public sealed class McpHttpClient : IMcpConnection
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(60)
    };

    private readonly string _url;
    private string _session = "";
    private string _token;
    private readonly string _clientId;
    private readonly bool _allowOAuth;
    private readonly Func<string, Task> _openBrowser;
    private readonly Action<McpToken>? _onToken;
    private int _nextId;

    private McpHttpClient(string url, McpServerConfig config,
        Func<string, Task>? openBrowser, Action<McpToken>? onToken)
    {
        _url = url;
        _token = config.AccessToken;
        _clientId = config.ClientId;
        _allowOAuth = config.UseOAuth;
        _openBrowser = openBrowser ?? McpOAuth.OpenInBrowserAsync;
        _onToken = onToken;
    }

    public static async Task<McpHttpClient> StartAsync(McpServerConfig config, CancellationToken ct,
        Func<string, Task>? openBrowser = null, Action<McpToken>? onToken = null)
    {
        if (string.IsNullOrWhiteSpace(config.Url))
            throw new InvalidOperationException("mcp_url_required");
        if (!Uri.TryCreate(config.Url.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new InvalidOperationException("mcp_url_invalid");
        var client = new McpHttpClient(uri.ToString(), config, openBrowser, onToken);
        await client.InitializeAsync(ct);
        return client;
    }

    private async Task InitializeAsync(CancellationToken ct)
    {
        await SendAsync("initialize", new JsonObject
        {
            ["protocolVersion"] = "2024-11-05",
            ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "MinuAI Pro", ["version"] = "1.0" }
        }, ct);
        await NotifyAsync("notifications/initialized", ct);
    }

    private async Task NotifyAsync(string method, CancellationToken ct)
    {
        var request = new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method };
        using var message = BuildMessage(request);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(30));
        using var response = await Http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        // A notification may answer 202 with no body; a failure here must not
        // hide a working initialize, so only a hard HTTP error is surfaced.
        if ((int)response.StatusCode >= 500)
            throw new InvalidOperationException("mcp_http_" + (int)response.StatusCode);
    }

    private HttpRequestMessage BuildMessage(JsonObject request)
    {
        var message = new HttpRequestMessage(HttpMethod.Post, _url)
        {
            Content = new StringContent(request.ToJsonString(), Encoding.UTF8, "application/json")
        };
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        if (_session.Length > 0)
            message.Headers.TryAddWithoutValidation("Mcp-Session-Id", _session);
        if (_token.Length > 0)
            message.Headers.TryAddWithoutValidation("Authorization", "Bearer " + _token);
        return message;
    }

    private async Task<JsonObject> SendAsync(string method, JsonObject? parameters, CancellationToken ct)
    {
        var id = ++_nextId;
        var request = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["method"] = method
        };
        if (parameters is not null) request["params"] = parameters;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(30));

        HttpResponseMessage response;
        using (var message = BuildMessage(request))
            response = await Http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cts.Token);

        if (response.StatusCode == HttpStatusCode.Unauthorized && _allowOAuth)
        {
            response.Dispose();
            var (token, error) = await McpOAuth.AuthorizeAsync(_url, _clientId, _openBrowser, cts.Token);
            if (token is null)
                throw new InvalidOperationException("mcp_oauth_failed: " + error);
            _token = token.AccessToken;
            _onToken?.Invoke(token);
            using var retry = BuildMessage(request);
            response = await Http.SendAsync(retry, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        }
        using var final = response;
        if (!final.IsSuccessStatusCode)
            throw new InvalidOperationException("mcp_http_" + (int)final.StatusCode);
        if (_session.Length == 0 &&
            final.Headers.TryGetValues("Mcp-Session-Id", out var sessionValues))
            _session = sessionValues.FirstOrDefault() ?? "";

        var mediaType = final.Content.Headers.ContentType?.MediaType ?? "";
        if (mediaType.Contains("text/event-stream", StringComparison.OrdinalIgnoreCase))
            return await ReadEventStreamAsync(final, id, cts.Token);

        var text = await final.Content.ReadAsStringAsync(cts.Token);
        var root = JsonNode.Parse(text) as JsonObject
            ?? throw new InvalidOperationException("mcp_invalid_response");
        ThrowIfError(root);
        return root;
    }

    private static async Task<JsonObject> ReadEventStreamAsync(
        HttpResponseMessage response, int id, CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            var payload = line[5..].Trim();
            if (payload.Length == 0) continue;
            JsonObject? node;
            try { node = JsonNode.Parse(payload) as JsonObject; }
            catch { continue; }
            if (node is null) continue;
            if (node["id"] is JsonValue value && value.TryGetValue<int>(out var responseId) &&
                responseId == id)
            {
                ThrowIfError(node);
                return node;
            }
        }
        throw new InvalidOperationException("mcp_no_response");
    }

    private static void ThrowIfError(JsonObject node)
    {
        if (node["error"] is JsonObject error)
            throw new InvalidOperationException(
                "mcp_error: " + (error["message"]?.ToString() ?? "unknown"));
    }

    public async Task<JsonArray> ListToolsAsync(CancellationToken ct)
    {
        var response = await SendAsync("tools/list", new JsonObject(), ct);
        return response["result"]?["tools"] as JsonArray ?? new JsonArray();
    }

    public async Task<JsonObject> CallToolAsync(string name, JsonObject arguments, CancellationToken ct)
    {
        var response = await SendAsync("tools/call", new JsonObject
        {
            ["name"] = name,
            ["arguments"] = arguments
        }, ct);
        return response["result"] as JsonObject ?? new JsonObject();
    }

    public async Task<JsonArray> ListResourcesAsync(CancellationToken ct)
    {
        var response = await SendAsync("resources/list", new JsonObject(), ct);
        return response["result"]?["resources"] as JsonArray ?? new JsonArray();
    }

    public async Task<JsonArray> ListResourceTemplatesAsync(CancellationToken ct)
    {
        var response = await SendAsync("resources/templates/list", new JsonObject(), ct);
        return response["result"]?["resourceTemplates"] as JsonArray ?? new JsonArray();
    }

    public ValueTask DisposeAsync()
    {
        // No persistent connection to close; the session ends with the process.
        return ValueTask.CompletedTask;
    }
}
