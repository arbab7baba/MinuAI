using System.Diagnostics;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;

namespace MinuAI.Tools.Browser;

public sealed record BrowserTab(string Id, string Title, string Url, string WebSocketUrl);

/// <summary>One browser MinuAI knows how to drive.</summary>
public sealed record BrowserInfo(
    string Kind,
    string Name,
    string Path,
    bool SupportsCdp,
    string Note);

/// <summary>
/// Talks to the user's browser over the DevTools protocol. MinuAI does not ship
/// its own browser engine; it drives a Chromium-family browser that exposes a
/// debugging port. Firefox is detected for honesty but is not CDP-compatible.
/// </summary>
public static class BrowserLauncher
{
    private sealed record Candidate(string Kind, string Name, string[] RelativePaths, bool SupportsCdp, string Note);

    private static readonly Candidate[] Candidates =
    {
        new("chrome", "Google Chrome", new[]
        {
            @"Google\Chrome\Application\chrome.exe"
        }, true, ""),
        new("edge", "Microsoft Edge", new[]
        {
            @"Microsoft\Edge\Application\msedge.exe"
        }, true, ""),
        new("brave", "Brave", new[]
        {
            @"BraveSoftware\Brave-Browser\Application\brave.exe"
        }, true, ""),
        new("opera", "Opera", new[]
        {
            @"Programs\Opera\opera.exe",
            @"Programs\Opera GX\opera.exe",
            @"Opera\opera.exe"
        }, true, ""),
        new("vivaldi", "Vivaldi", new[]
        {
            @"Vivaldi\Application\vivaldi.exe"
        }, true, ""),
        new("chromium", "Chromium", new[]
        {
            @"Chromium\Application\chrome.exe"
        }, true, ""),
        new("firefox", "Mozilla Firefox", new[]
        {
            @"Mozilla Firefox\firefox.exe"
        }, false, "firefox_not_cdp")
    };

    private static IEnumerable<string> Roots()
    {
        yield return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    }

    private static string? Resolve(Candidate candidate)
    {
        foreach (var root in Roots())
        {
            if (root.Length == 0) continue;
            foreach (var relative in candidate.RelativePaths)
            {
                var path = Path.Combine(root, relative);
                if (File.Exists(path)) return path;
            }
        }
        return null;
    }

    /// <summary>Every browser MinuAI can see on this machine, installed or not.</summary>
    public static IReadOnlyList<BrowserInfo> Detect()
    {
        var found = new List<BrowserInfo>();
        foreach (var candidate in Candidates)
        {
            var path = Resolve(candidate);
            if (path is null) continue;
            found.Add(new BrowserInfo(candidate.Kind, candidate.Name, path, candidate.SupportsCdp, candidate.Note));
        }
        return found;
    }

    /// <summary>Resolves a kind (or "custom" with an explicit path) to an executable.</summary>
    public static BrowserInfo? Find(string? kind, string? customPath = null)
    {
        var key = (kind ?? "auto").Trim().ToLowerInvariant();
        if (key is "custom")
        {
            if (string.IsNullOrWhiteSpace(customPath) || !File.Exists(customPath)) return null;
            return new BrowserInfo("custom", Path.GetFileName(customPath), customPath, true, "");
        }
        if (key is "auto" or "")
        {
            var first = Detect().FirstOrDefault();
            return first;
        }
        var candidate = Candidates.FirstOrDefault(c => c.Kind == key);
        if (candidate is null) return null;
        var path = Resolve(candidate);
        return path is null ? null : new BrowserInfo(candidate.Kind, candidate.Name, path, candidate.SupportsCdp, candidate.Note);
    }

    public static string? FindChrome() => Find("auto")?.Path;

    public static Process? Launch(int port, string profileDir, bool headless = false)
        => Launch(port, profileDir, "auto", null, headless, out _);

    public static Process? Launch(int port, string profileDir, string? kind, string? customPath,
        bool headless, out string? error)
    {
        error = null;
        var browser = Find(kind, customPath);
        if (browser is null)
        {
            error = "browser_not_found";
            return null;
        }
        if (!browser.SupportsCdp)
        {
            error = browser.Note.Length > 0 ? browser.Note : "browser_not_cdp";
            return null;
        }
        Directory.CreateDirectory(profileDir);
        var start = new ProcessStartInfo(browser.Path)
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };
        start.ArgumentList.Add("--remote-debugging-port=" + port);
        start.ArgumentList.Add("--user-data-dir=" + profileDir);
        start.ArgumentList.Add("--no-first-run");
        start.ArgumentList.Add("--no-default-browser-check");
        if (headless)
        {
            start.ArgumentList.Add("--headless=new");
            start.ArgumentList.Add("--disable-gpu");
        }
        start.ArgumentList.Add("about:blank");
        return Process.Start(start);
    }
}

public static class Cdp
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    public static async Task<(bool Ok, string Error)> ProbeAsync(string endpoint, CancellationToken ct)
    {
        try
        {
            var body = await Http.GetStringAsync(endpoint.TrimEnd('/') + "/json/version", ct);
            return (true, body);
        }
        catch (Exception ex)
        {
            return (false, ex.GetType().Name);
        }
    }

    /// <summary>Reads the attached browser's product name from /json/version.</summary>
    public static async Task<(bool Ok, string Browser, string Detail)> StatusAsync(string endpoint, CancellationToken ct)
    {
        try
        {
            var body = await Http.GetStringAsync(endpoint.TrimEnd('/') + "/json/version", ct);
            var browser = "";
            if (JsonNode.Parse(body) is JsonObject version)
                browser = version["Browser"]?.ToString() ?? "";
            return (true, browser, body);
        }
        catch (Exception ex)
        {
            return (false, "", ex.GetType().Name);
        }
    }

    public static async Task<List<BrowserTab>> TabsAsync(string endpoint, CancellationToken ct)
    {
        var body = await Http.GetStringAsync(endpoint.TrimEnd('/') + "/json/list", ct);
        var tabs = new List<BrowserTab>();
        if (JsonNode.Parse(body) is JsonArray items)
        {
            foreach (var item in items)
            {
                if (item is not JsonObject tab) continue;
                if (tab["type"]?.ToString() != "page") continue;
                tabs.Add(ParseTab(tab));
            }
        }
        return tabs;
    }

    public static async Task<BrowserTab?> NewTabAsync(string endpoint, string? url, CancellationToken ct)
    {
        var target = endpoint.TrimEnd('/') + "/json/new";
        if (!string.IsNullOrWhiteSpace(url))
            target += "?" + Uri.EscapeDataString(url.Trim());

        using var put = new HttpRequestMessage(HttpMethod.Put, target);
        using var response = await Http.SendAsync(put, ct);
        HttpResponseMessage effective = response;
        if (response.StatusCode == System.Net.HttpStatusCode.MethodNotAllowed)
        {
            // Older Chromium builds only accept GET on /json/new.
            effective = await Http.GetAsync(target, ct);
        }
        using var toDispose = ReferenceEquals(effective, response) ? null : effective;
        if (!effective.IsSuccessStatusCode) return null;
        var body = await effective.Content.ReadAsStringAsync(ct);
        return JsonNode.Parse(body) is JsonObject tab ? ParseTab(tab) : null;
    }

    public static async Task<bool> ActivateTabAsync(string endpoint, string tabId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(tabId)) return false;
        using var response = await Http.GetAsync(
            endpoint.TrimEnd('/') + "/json/activate/" + Uri.EscapeDataString(tabId.Trim()), ct);
        return response.IsSuccessStatusCode;
    }

    public static async Task<bool> CloseTabAsync(string endpoint, string tabId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(tabId)) return false;
        using var response = await Http.GetAsync(
            endpoint.TrimEnd('/') + "/json/close/" + Uri.EscapeDataString(tabId.Trim()), ct);
        return response.IsSuccessStatusCode;
    }

    private static BrowserTab ParseTab(JsonObject tab) => new(
        tab["id"]?.ToString() ?? "",
        tab["title"]?.ToString() ?? "",
        tab["url"]?.ToString() ?? "",
        tab["webSocketDebuggerUrl"]?.ToString() ?? "");
}

public sealed class CdpSession : IAsyncDisposable
{
    private readonly ClientWebSocket _socket;
    private readonly Dictionary<int, TaskCompletionSource<JsonObject>> _pending = new();
    private readonly object _gate = new();
    private readonly Task _reader;
    private int _nextId;

    private CdpSession(ClientWebSocket socket)
    {
        _socket = socket;
        _reader = Task.Run(ReadLoopAsync);
    }

    public static async Task<CdpSession> ConnectAsync(string webSocketUrl, CancellationToken ct)
    {
        var socket = new ClientWebSocket();
        await socket.ConnectAsync(new Uri(webSocketUrl), ct);
        return new CdpSession(socket);
    }

    private async Task ReadLoopAsync()
    {
        var buffer = new byte[64 * 1024];
        var builder = new StringBuilder();
        try
        {
            while (_socket.State == WebSocketState.Open)
            {
                var result = await _socket.ReceiveAsync(buffer, CancellationToken.None);
                if (result.MessageType == WebSocketMessageType.Close) break;
                builder.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
                if (!result.EndOfMessage) continue;
                var message = builder.ToString();
                builder.Clear();
                JsonObject? json;
                try { json = JsonNode.Parse(message) as JsonObject; }
                catch { continue; }
                if (json?["id"] is JsonValue idValue && idValue.TryGetValue<int>(out var id))
                {
                    TaskCompletionSource<JsonObject>? pending;
                    lock (_gate)
                    {
                        if (_pending.Remove(id, out pending)) { }
                    }
                    pending?.TrySetResult(json);
                }
            }
        }
        catch
        {
            // socket closed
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
                pending.TrySetException(new InvalidOperationException("cdp_closed"));
        }
    }

    public async Task<JsonObject> SendAsync(string method, JsonObject? parameters, CancellationToken ct)
    {
        int id;
        TaskCompletionSource<JsonObject> completion;
        lock (_gate)
        {
            id = ++_nextId;
            completion = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[id] = completion;
        }
        var request = new JsonObject { ["id"] = id, ["method"] = method };
        if (parameters is not null) request["params"] = parameters;
        var bytes = Encoding.UTF8.GetBytes(request.ToJsonString());
        await _socket.SendAsync(bytes, WebSocketMessageType.Text, true, ct);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        await using var registration = timeout.Token.Register(() => completion.TrySetCanceled());
        var response = await completion.Task;
        if (response["error"] is JsonObject error)
            throw new InvalidOperationException("cdp_error: " + (error["message"]?.ToString() ?? "unknown"));
        return response["result"] as JsonObject ?? new JsonObject();
    }

    public async Task<string> NavigateAsync(string url, CancellationToken ct)
    {
        var result = await SendAsync("Page.navigate", new JsonObject { ["url"] = url }, ct);
        return result["frameId"]?.ToString() ?? "";
    }

    public async Task<string> EvaluateAsync(string expression, CancellationToken ct)
    {
        var result = await SendAsync("Runtime.evaluate", new JsonObject
        {
            ["expression"] = expression,
            ["returnByValue"] = true,
            ["awaitPromise"] = true
        }, ct);
        var value = result["result"]?["value"];
        return value?.ToString() ?? "";
    }

    public async Task<byte[]> ScreenshotAsync(
        CancellationToken ct, bool fullPage = false, string format = "png")
    {
        var safeFormat = string.Equals(format, "jpeg", StringComparison.OrdinalIgnoreCase)
            ? "jpeg" : "png";
        var parameters = new JsonObject { ["format"] = safeFormat };
        if (fullPage) parameters["captureBeyondViewport"] = true;
        var result = await SendAsync("Page.captureScreenshot", parameters, ct);
        var base64 = result["data"]?.ToString() ?? "";
        return base64.Length == 0 ? Array.Empty<byte>() : Convert.FromBase64String(base64);
    }

    public async Task<bool> WaitForLoadAsync(CancellationToken ct, int timeoutSeconds = 15)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(Math.Clamp(timeoutSeconds, 1, 60));
        while (DateTimeOffset.UtcNow < deadline && !ct.IsCancellationRequested)
        {
            var state = await EvaluateAsync("document.readyState", ct);
            if (string.Equals(state, "complete", StringComparison.OrdinalIgnoreCase))
                return true;
            await Task.Delay(200, ct);
        }
        return false;
    }

    public async Task ClickAsync(string selector, CancellationToken ct)
    {
        await EvaluateAsync(
            "(() => { const el = document.querySelector(" + JsonValue.Create(selector).ToJsonString() +
            "); if (!el) throw new Error('not found'); el.click(); return 'clicked'; })()", ct);
    }

    public async Task TypeAsync(string selector, string text, CancellationToken ct)
    {
        await EvaluateAsync(
            "(() => { const el = document.querySelector(" + JsonValue.Create(selector).ToJsonString() +
            "); if (!el) throw new Error('not found'); el.focus(); el.value = " +
            JsonValue.Create(text).ToJsonString() + "; el.dispatchEvent(new Event('input',{bubbles:true}));" +
            " return 'typed'; })()", ct);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_socket.State == WebSocketState.Open)
                await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
        }
        catch { }
        try { await _reader; } catch { }
        _socket.Dispose();
    }
}
