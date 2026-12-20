using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using MinuAI.Core.Security;
using MinuAI.Tools.Storage;

namespace MinuAI.Tools.Connectors;

public sealed class Connector
{
    public string Id { get; set; } = "con_" + Guid.NewGuid().ToString("n")[..12];
    public string Name { get; set; } = "";
    public string BaseUrl { get; set; } = "";
    public string Method { get; set; } = "GET";
    public string HeadersJson { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// User-defined HTTP connectors. Headers (which may hold API tokens) are sealed
/// with Windows DPAPI on disk. Every call requires explicit UI approval and is
/// written to connectors.log without header values or secrets.
/// </summary>
public sealed class ConnectorStore
{
    private const string DpapiPrefix = "dpapi:";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly string _path;
    private readonly string _logPath;
    private readonly object _gate = new();
    private List<Connector> _items;

    public ConnectorStore(string dataDir)
    {
        _path = Path.Combine(dataDir, "connectors.json");
        _logPath = Path.Combine(dataDir, "connectors.log");
        _items = JsonFile.Load<List<Connector>>(_path);
        var migrated = false;
        foreach (var item in _items)
        {
            if (!string.IsNullOrEmpty(item.HeadersJson) &&
                !item.HeadersJson.StartsWith(DpapiPrefix, StringComparison.Ordinal))
            {
                item.HeadersJson = Vault.Protect(item.HeadersJson);
                migrated = true;
            }
        }
        if (migrated) JsonFile.Save(_path, _items);
    }

    public List<Connector> All()
    {
        lock (_gate) return _items.OrderByDescending(c => c.CreatedAt).ToList();
    }

    public Connector? Get(string id)
    {
        lock (_gate) return _items.FirstOrDefault(c => c.Id == id);
    }

    public Connector Create(string name, string baseUrl, string method, string headersJson)
    {
        var rawHeaders = string.IsNullOrWhiteSpace(headersJson) ? "{}" : headersJson.Trim();
        var connector = new Connector
        {
            Name = string.IsNullOrWhiteSpace(name) ? "Connector" : name.Trim(),
            BaseUrl = (baseUrl ?? "").Trim(),
            Method = NormalizeMethod(method),
            HeadersJson = Vault.Protect(rawHeaders)
        };
        lock (_gate)
        {
            _items.Add(connector);
            JsonFile.Save(_path, _items);
        }
        return connector;
    }

    public bool SetEnabled(string id, bool enabled)
    {
        lock (_gate)
        {
            var item = _items.FirstOrDefault(c => c.Id == id);
            if (item is null) return false;
            item.Enabled = enabled;
            JsonFile.Save(_path, _items);
            return true;
        }
    }

    public bool Delete(string id)
    {
        lock (_gate)
        {
            var removed = _items.RemoveAll(c => c.Id == id) > 0;
            if (removed) JsonFile.Save(_path, _items);
            return removed;
        }
    }

    public async Task<(bool Ok, int Status, string Body, string Error)> CallAsync(
        string id, string body, CancellationToken ct)
    {
        var connector = Get(id);
        if (connector is null) return (false, 0, "", "connector_not_found");
        if (!connector.Enabled) return (false, 0, "", "connector_disabled");
        if (!Uri.TryCreate(connector.BaseUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != "http" && uri.Scheme != "https"))
            return (false, 0, "", "connector_url_invalid");

        var method = NormalizeMethod(connector.Method);
        var httpMethod = method switch
        {
            "POST" => HttpMethod.Post,
            "PUT" => HttpMethod.Put,
            "PATCH" => HttpMethod.Patch,
            "DELETE" => HttpMethod.Delete,
            _ => HttpMethod.Get
        };

        try
        {
            using var request = new HttpRequestMessage(httpMethod, uri);
            if (method is "POST" or "PUT" or "PATCH")
                request.Content = new StringContent(body ?? "", Encoding.UTF8, "application/json");

            var headersRaw = UnsealHeaders(connector.HeadersJson);
            if (!string.IsNullOrWhiteSpace(headersRaw))
            {
                try
                {
                    if (JsonNode.Parse(headersRaw) is JsonObject headers)
                        foreach (var pair in headers)
                            if (pair.Value is not null)
                                request.Headers.TryAddWithoutValidation(pair.Key, pair.Value.ToString());
                }
                catch
                {
                    // ignore malformed header JSON
                }
            }

            using var response = await Http.SendAsync(request, ct);
            var text = await response.Content.ReadAsStringAsync(ct);
            if (text.Length > 20_000) text = text[..20_000] + "…";
            Log(connector, (int)response.StatusCode, text.Length);
            return (response.IsSuccessStatusCode, (int)response.StatusCode, text, "");
        }
        catch (TaskCanceledException)
        {
            Log(connector, 0, 0);
            return (false, 0, "", "connector_timeout");
        }
        catch (Exception ex)
        {
            Log(connector, 0, 0);
            return (false, 0, "", "connector_failed: " + ex.GetType().Name);
        }
    }

    private static string NormalizeMethod(string? method) =>
        (method ?? "GET").Trim().ToUpperInvariant() switch
        {
            "POST" => "POST",
            "PUT" => "PUT",
            "PATCH" => "PATCH",
            "DELETE" => "DELETE",
            _ => "GET"
        };

    private static string UnsealHeaders(string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return "";
        return stored.StartsWith(DpapiPrefix, StringComparison.Ordinal)
            ? Vault.Unprotect(stored)
            : stored;
    }

    private void Log(Connector connector, int status, int length)
    {
        try
        {
            var line = $"{DateTimeOffset.UtcNow:O}\t{connector.Name}\t{connector.Method}\t" +
                       $"{connector.BaseUrl}\tstatus={status}\tbytes={length}{Environment.NewLine}";
            File.AppendAllText(_logPath, line, new UTF8Encoding(false));
        }
        catch
        {
            // logging must not break the call
        }
    }
}
