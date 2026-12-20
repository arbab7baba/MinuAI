using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using MinuAI.Tools.Storage;

namespace MinuAI.Tools.Mcp;

public sealed class McpServerConfig
{
    public string Id { get; set; } = "mcp_" + Guid.NewGuid().ToString("n")[..12];
    public string Name { get; set; } = "";
    /// <summary>stdio (default) or http (streamable HTTP JSON-RPC).</summary>
    public string Transport { get; set; } = "stdio";
    public string Command { get; set; } = "";
    public string Arguments { get; set; } = "";
    public string WorkingDirectory { get; set; } = "";
    public string Url { get; set; } = "";
    public bool UseOAuth { get; set; } = true;
    public string ClientId { get; set; } = "";
    public string AccessToken { get; set; } = "";
    public string RefreshToken { get; set; } = "";
    public long TokenExpires { get; set; }
    public bool Enabled { get; set; } = true;
}

/// <summary>The methods the app needs from any MCP transport.</summary>
public interface IMcpConnection : IAsyncDisposable
{
    Task<JsonArray> ListToolsAsync(CancellationToken ct);
    Task<JsonObject> CallToolAsync(string name, JsonObject arguments, CancellationToken ct);
    Task<JsonArray> ListResourcesAsync(CancellationToken ct);
    Task<JsonArray> ListResourceTemplatesAsync(CancellationToken ct);
}

/// <summary>Persisted MCP server definitions. Disabled until the user enables them.</summary>
public sealed class McpServerStore
{
    private readonly string _path;
    private readonly object _gate = new();
    private List<McpServerConfig> _items;

    public McpServerStore(string dataDir)
    {
        _path = Path.Combine(dataDir, "mcp.json");
        _items = JsonFile.Load<List<McpServerConfig>>(_path);
    }

    public List<McpServerConfig> All()
    {
        lock (_gate) return _items.OrderBy(m => m.Name).ToList();
    }

    public McpServerConfig? Get(string id)
    {
        lock (_gate) return _items.FirstOrDefault(m => m.Id == id);
    }

    public McpServerConfig Create(string name, string command, string arguments,
        string workingDirectory, bool enabled, string transport = "stdio", string url = "")
    {
        var config = new McpServerConfig
        {
            Name = string.IsNullOrWhiteSpace(name) ? "MCP server" : name.Trim(),
            Transport = string.IsNullOrWhiteSpace(transport) ? "stdio" : transport.Trim().ToLowerInvariant(),
            Command = command ?? "",
            Arguments = arguments ?? "",
            WorkingDirectory = workingDirectory ?? "",
            Url = url ?? "",
            Enabled = enabled
        };
        lock (_gate)
        {
            _items.Add(config);
            JsonFile.Save(_path, _items);
        }
        return config;
    }

    public bool Delete(string id)
    {
        lock (_gate)
        {
            var removed = _items.RemoveAll(m => m.Id == id) > 0;
            if (removed) JsonFile.Save(_path, _items);
            return removed;
        }
    }

    /// <summary>Persists OAuth state after a successful authorization.</summary>
    public void Update(McpServerConfig config)
    {
        lock (_gate)
        {
            var index = _items.FindIndex(item => item.Id == config.Id);
            if (index < 0) return;
            _items[index] = config;
            JsonFile.Save(_path, _items);
        }
    }
}

/// <summary>
/// A real MCP client over stdio: newline-delimited JSON-RPC 2.0. It supports
/// initialize, tools/list, tools/call, resources/list and resources/templates/list.
/// </summary>
public sealed class McpClient : IMcpConnection
{
    private readonly Process _process;
    private readonly StreamWriter _input;
    private readonly Dictionary<int, TaskCompletionSource<JsonObject>> _pending = new();
    private readonly object _gate = new();
    private readonly Task _reader;
    private int _nextId;
    private bool _disposed;

    private McpClient(Process process)
    {
        _process = process;
        _input = process.StandardInput;
        _input.AutoFlush = true;
        _reader = Task.Run(ReadLoopAsync);
    }

    public static async Task<McpClient> StartAsync(McpServerConfig config, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(config.Command))
            throw new InvalidOperationException("mcp_command_required");

        var start = new ProcessStartInfo(config.Command)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        if (!string.IsNullOrWhiteSpace(config.Arguments))
            foreach (var argument in SplitArguments(config.Arguments)) start.ArgumentList.Add(argument);
        if (!string.IsNullOrWhiteSpace(config.WorkingDirectory) &&
            Directory.Exists(config.WorkingDirectory))
            start.WorkingDirectory = config.WorkingDirectory;

        var process = Process.Start(start) ?? throw new InvalidOperationException("mcp_start_failed");
        var client = new McpClient(process);
        await client.InitializeAsync(ct);
        return client;
    }

    private static IEnumerable<string> SplitArguments(string arguments)
    {
        var builder = new StringBuilder();
        var quoted = false;
        foreach (var ch in arguments)
        {
            if (ch == '"') { quoted = !quoted; continue; }
            if (ch == ' ' && !quoted)
            {
                if (builder.Length > 0) { yield return builder.ToString(); builder.Clear(); }
                continue;
            }
            builder.Append(ch);
        }
        if (builder.Length > 0) yield return builder.ToString();
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            while (true)
            {
                var line = await _process.StandardOutput.ReadLineAsync();
                if (line is null) break;
                if (line.Length == 0) continue;
                JsonObject? message;
                try { message = JsonNode.Parse(line) as JsonObject; }
                catch { continue; }
                if (message is null) continue;
                if (message["id"] is JsonValue idValue && idValue.TryGetValue<int>(out var id))
                {
                    TaskCompletionSource<JsonObject>? pending;
                    lock (_gate)
                    {
                        if (_pending.Remove(id, out pending)) { }
                    }
                    pending?.TrySetResult(message);
                }
            }
        }
        catch
        {
            // The process closed; pending calls time out.
        }
        finally
        {
            List<TaskCompletionSource<JsonObject>> waiting;
            lock (_gate)
            {
                waiting = _pending.Values.ToList();
                _pending.Clear();
            }
            foreach (var pending in waiting)
                pending.TrySetException(new InvalidOperationException("mcp_closed"));
        }
    }

    private async Task<JsonObject> SendAsync(string method, JsonObject? parameters, CancellationToken ct)
    {
        int id;
        TaskCompletionSource<JsonObject> completion;
        lock (_gate)
        {
            id = ++_nextId;
            completion = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[id] = completion;
        }
        var request = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["method"] = method
        };
        if (parameters is not null) request["params"] = parameters;
        await _input.WriteLineAsync(request.ToJsonString());

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        await using var registration = timeout.Token.Register(() => completion.TrySetCanceled());
        var response = await completion.Task;
        if (response["error"] is JsonObject error)
            throw new InvalidOperationException("mcp_error: " + (error["message"]?.ToString() ?? "unknown"));
        return response;
    }

    private async Task InitializeAsync(CancellationToken ct)
    {
        await SendAsync("initialize", new JsonObject
        {
            ["protocolVersion"] = "2024-11-05",
            ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "MinuAI Pro", ["version"] = "1.0" }
        }, ct);
        await _input.WriteLineAsync(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["method"] = "notifications/initialized"
        }.ToJsonString());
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

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        try { _process.StandardInput.Close(); } catch { }
        try
        {
            if (!_process.HasExited) _process.Kill(entireProcessTree: true);
        }
        catch { }
        try { await _reader; } catch { }
        _process.Dispose();
    }
}
