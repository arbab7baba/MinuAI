using System.Text;
using System.Text.Json.Nodes;
using MinuAI.Agent;

namespace MinuAI.Tools.Mcp;

/// <summary>
/// Exposes the tools of every enabled MCP server to the agent loop as
/// <c>mcp.&lt;server&gt;.&lt;tool&gt;</c>. Connections are opened once and reused.
/// </summary>
public sealed class McpToolRunner : IToolRunner, IAsyncDisposable
{
    private sealed record Entry(IMcpConnection Connection, string RemoteName);

    private readonly Func<List<McpServerConfig>> _configs;
    private readonly Action<McpServerConfig>? _save;
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private readonly object _gate = new();
    private bool _loaded;

    public McpToolRunner(Func<List<McpServerConfig>> configs,
        Action<McpServerConfig>? save = null)
    {
        _configs = configs;
        _save = save;
    }

    public IReadOnlyList<string> Names
    {
        get { lock (_gate) return _entries.Keys.ToList(); }
    }

    public async Task EnsureAsync(CancellationToken ct)
    {
        if (_loaded) return;
        await RefreshAsync(ct);
    }

    /// <summary>Reconnects to every enabled server and rebuilds the tool map.</summary>
    public async Task RefreshAsync(CancellationToken ct)
    {
        await _loadGate.WaitAsync(ct);
        try
        {
            var next = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
            var opened = new List<IMcpConnection>();
            foreach (var config in _configs().Where(IsUsable))
            {
                IMcpConnection connection;
                try
                {
                    connection = config.Transport == "http"
                        ? await McpHttpClient.StartAsync(config, ct, null, token =>
                        {
                            config.AccessToken = token.AccessToken;
                            config.RefreshToken = token.RefreshToken;
                            config.TokenExpires = token.ExpiresAtUnix;
                            _save?.Invoke(config);
                        })
                        : await McpClient.StartAsync(config, ct);
                }
                catch
                {
                    continue;
                }
                opened.Add(connection);

                JsonArray tools;
                try { tools = await connection.ListToolsAsync(ct); }
                catch
                {
                    await connection.DisposeAsync();
                    continue;
                }

                var server = Safe(config.Name.Length > 0 ? config.Name : config.Id);
                foreach (var tool in tools.OfType<JsonObject>())
                {
                    var remote = tool["name"]?.ToString() ?? "";
                    if (remote.Length == 0) continue;
                    next["mcp." + server + "." + Safe(remote)] = new Entry(connection, remote);
                }
            }

            List<IMcpConnection> stale;
            lock (_gate)
            {
                stale = _entries.Values.Select(entry => entry.Connection).Distinct().ToList();
                _entries.Clear();
                foreach (var (name, entry) in next) _entries[name] = entry;
                _loaded = true;
            }
            foreach (var connection in stale)
                await connection.DisposeAsync();
            foreach (var connection in opened.Where(connection =>
                         !next.Values.Any(entry => ReferenceEquals(entry.Connection, connection))))
                await connection.DisposeAsync();
        }
        finally
        {
            _loadGate.Release();
        }
    }

    private static bool IsUsable(McpServerConfig config) =>
        config.Enabled && (config.Transport == "http"
            ? !string.IsNullOrWhiteSpace(config.Url)
            : !string.IsNullOrWhiteSpace(config.Command));

    private static string Safe(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var ch in value)
            builder.Append(char.IsLetterOrDigit(ch) || ch is '_' or '-' or '.'
                ? ch
                : '-');
        return builder.Length == 0 ? "server" : builder.ToString();
    }

    public async Task<ToolOutcome> RunAsync(string tool, JsonObject args, CancellationToken ct)
    {
        Entry? entry;
        lock (_gate) _entries.TryGetValue(tool, out entry);
        if (entry is null) return new ToolOutcome(false, "unknown_tool: " + tool);

        try
        {
            // The caller's args object may already be attached to a parsed
            // message; a JSON node cannot have two parents.
            var payload = args.DeepClone() as JsonObject ?? new JsonObject();
            var result = await entry.Connection.CallToolAsync(entry.RemoteName, payload, ct);
            var text = Describe(result);
            var failed = result["isError"] is JsonValue flag &&
                         flag.TryGetValue<bool>(out var isError) && isError;
            return new ToolOutcome(!failed, text);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new ToolOutcome(false, "mcp_error: " + ex.Message);
        }
    }

    private static string Describe(JsonObject result)
    {
        if (result["content"] is not JsonArray content)
            return result.ToJsonString();
        var parts = new List<string>();
        foreach (var item in content.OfType<JsonObject>())
        {
            var type = item["type"]?.ToString() ?? "";
            if (type == "text")
                parts.Add(item["text"]?.ToString() ?? "");
            else if (type == "resource")
                parts.Add(item["resource"]?.ToJsonString() ?? "");
            else
                parts.Add(item.ToJsonString());
        }
        return parts.Count > 0 ? string.Join("\n", parts) : result.ToJsonString();
    }

    public async ValueTask DisposeAsync()
    {
        List<IMcpConnection> connections;
        lock (_gate)
        {
            connections = _entries.Values.Select(entry => entry.Connection).Distinct().ToList();
            _entries.Clear();
        }
        foreach (var connection in connections)
        {
            try { await connection.DisposeAsync(); } catch { }
        }
    }
}
