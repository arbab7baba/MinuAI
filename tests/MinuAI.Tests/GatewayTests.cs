using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using MinuAI.Core;
using MinuAI.Core.Gateway;
using MinuAI.Core.Security;

namespace MinuAI.Tests;

public sealed class ModelResolverTests
{
    private static AppState BuildState()
    {
        var state = new AppState();
        state.Providers.Add(new Provider { Id = "prv_a", Name = "A", Enabled = true });
        state.Providers.Add(new Provider { Id = "prv_b", Name = "B", Enabled = false });
        state.Models.Add(new ModelEntry { ProviderId = "prv_a", ModelId = "gpt-x", DisplayName = "GPT X" });
        state.Models.Add(new ModelEntry { ProviderId = "prv_b", ModelId = "gpt-y", DisplayName = "GPT Y" });
        return state;
    }

    [Fact]
    public void ResolvesProviderAndModel()
    {
        var list = ModelResolver.Resolve(BuildState(), "prv_a/gpt-x");
        Assert.Single(list);
        Assert.Equal("gpt-x", list[0].ModelId);
    }

    [Fact]
    public void ResolvesByModelIdAndDisplayName()
    {
        Assert.Single(ModelResolver.Resolve(BuildState(), "gpt-x"));
        Assert.Single(ModelResolver.Resolve(BuildState(), "GPT X"));
    }

    [Fact]
    public void SkipsDisabledProviders()
    {
        Assert.Empty(ModelResolver.Resolve(BuildState(), "gpt-y"));
        Assert.Empty(ModelResolver.Resolve(BuildState(), "prv_b/gpt-y"));
        Assert.Empty(ModelResolver.Resolve(BuildState(), ""));
    }

    [Fact]
    public void CatalogHonoursFreeFilter()
    {
        var state = BuildState();
        state.Models[0].IsFree = true;
        Assert.Single(ModelResolver.Catalog(state, freeOnly: true));
        Assert.True(ModelResolver.IsFree(state, "gpt-x"));
        Assert.False(ModelResolver.IsFree(state, "gpt-y"));
    }
}

public sealed class AnthropicBridgeTests
{
    [Fact]
    public void BuildsAnthropicRequest()
    {
        var openAi = new JsonObject
        {
            ["model"] = "claude-x",
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "system", ["content"] = "be brief" },
                new JsonObject { ["role"] = "user", ["content"] = "hello" }
            },
            ["max_tokens"] = 128
        };
        var body = AnthropicBridge.Request(openAi, "claude-x");
        Assert.Equal("claude-x", body["model"]!.GetValue<string>());
        Assert.Equal("be brief", body["system"]!.GetValue<string>());
        Assert.Equal(128, body["max_tokens"]!.GetValue<int>());
        Assert.Single(body["messages"]!.AsArray());
    }

    [Fact]
    public void ConvertsAnthropicResponse()
    {
        var converted = AnthropicBridge.Response("""
            {"content":[{"type":"text","text":"Hi "},{"type":"text","text":"there"}],
             "usage":{"input_tokens":3,"output_tokens":2}}
            """, "claude-x");
        var message = converted["choices"]![0]!["message"]!;
        Assert.Equal("Hi there", message["content"]!.GetValue<string>());
        Assert.Equal(5, converted["usage"]!["total_tokens"]!.GetValue<int>());
    }

    [Fact]
    public async Task ConvertsAnthropicStreamToOpenAiChunks()
    {
        const string sse = """
            event: content_block_delta
            data: {"type":"content_block_delta","delta":{"type":"text_delta","text":"Hel"}}

            event: content_block_delta
            data: {"type":"content_block_delta","delta":{"type":"text_delta","text":"lo"}}

            event: message_stop
            data: {"type":"message_stop"}

            """;
        using var source = new MemoryStream(Encoding.UTF8.GetBytes(sse));
        using var target = new MemoryStream();
        await AnthropicBridge.StreamAsync(source, target, "claude-x", CancellationToken.None);
        var output = Encoding.UTF8.GetString(target.ToArray());
        Assert.Contains("\"content\":\"Hel\"", output);
        Assert.Contains("\"content\":\"lo\"", output);
        Assert.Contains("data: [DONE]", output);
    }
}

public sealed class RouterTests : IAsyncLifetime
{
    private HttpListener _upstream = null!;
    private int _port;
    private CancellationTokenSource _cts = null!;
    private Task _loop = null!;
    private Store _store = null!;
    private AppState _state = null!;
    private Router _router = null!;

    public Task InitializeAsync()
    {
        _port = FreePort();
        _upstream = new HttpListener();
        _upstream.Prefixes.Add($"http://127.0.0.1:{_port}/");
        _upstream.Start();
        _cts = new CancellationTokenSource();
        _loop = Task.Run(LoopAsync);

        _store = new Store(Path.Combine(Path.GetTempPath(), "minu-router-" + Guid.NewGuid().ToString("n")));
        _state = new AppState();
        _state.Providers.Add(new Provider
        {
            Id = "prv_stub",
            Name = "Stub",
            BaseUrl = $"http://127.0.0.1:{_port}/v1",
            Accounts =
            {
                new Account { Id = "a1", Secret = Vault.Protect("sk-quota") },
                new Account { Id = "a2", Secret = Vault.Protect("sk-good") }
            }
        });
        _state.Models.Add(new ModelEntry { ProviderId = "prv_stub", ModelId = "gpt-test" });
        _router = new Router(_state, _store);
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        _cts.Cancel();
        _upstream.Stop();
        try { _loop.Wait(2000); } catch { }
        return Task.CompletedTask;
    }

    private async Task LoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try { ctx = await _upstream.GetContextAsync(); }
            catch { return; }
            _ = Task.Run(() => HandleAsync(ctx));
        }
    }

    private static async Task HandleAsync(HttpListenerContext ctx)
    {
        string raw;
        using (var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
            raw = await reader.ReadToEndAsync();
        var key = ctx.Request.Headers["Authorization"]?.Replace("Bearer ", "") ?? "";
        var model = "";
        try { model = (JsonNode.Parse(raw) as JsonObject)?.Str("model") ?? ""; }
        catch { }

        byte[] payload;
        if (key.Contains("quota"))
        {
            ctx.Response.StatusCode = 429;
            payload = Encoding.UTF8.GetBytes("""{"error":{"message":"quota"}}""");
        }
        else if (key.Contains("bad"))
        {
            ctx.Response.StatusCode = 401;
            payload = Encoding.UTF8.GetBytes("""{"error":{"message":"bad key"}}""");
        }
        else if (model == "bad-model")
        {
            ctx.Response.StatusCode = 400;
            payload = Encoding.UTF8.GetBytes("""{"error":{"message":"bad request"}}""");
        }
        else
        {
            ctx.Response.StatusCode = 200;
            payload = Encoding.UTF8.GetBytes("""{"choices":[{"message":{"role":"assistant","content":"ok"}}]}""");
        }
        ctx.Response.ContentType = "application/json";
        ctx.Response.ContentLength64 = payload.Length;
        await ctx.Response.OutputStream.WriteAsync(payload);
        ctx.Response.Close();
    }

    [Fact]
    public async Task FailsOverFromQuotaToNextAccount()
    {
        var result = await _router.SendAsync("gpt-test",
            new JsonObject { ["model"] = "gpt-test", ["messages"] = new JsonArray() },
            stream: false, CancellationToken.None);

        Assert.True(result.Ok);
        Assert.Equal("prv_stub", result.Provider!.Id);
        Assert.Contains(result.Attempts, a => a.Status == "quota");
        Assert.Contains(result.Attempts, a => a.Status == "ok");
        result.Upstream!.Dispose();
    }

    [Fact]
    public async Task DoesNotFailOverOnBadRequest()
    {
        _state.Models.Add(new ModelEntry { ProviderId = "prv_stub", ModelId = "bad-model" });
        var result = await _router.SendAsync("bad-model",
            new JsonObject { ["model"] = "bad-model", ["messages"] = new JsonArray() },
            stream: false, CancellationToken.None);

        Assert.False(result.Ok);
        Assert.Equal("upstream_rejected", result.ErrorCode);
        Assert.Equal(400, result.Status);
        Assert.Equal("bad_request", result.Attempts[^1].Status);
        Assert.DoesNotContain(result.Attempts, a => a.Status == "ok");
    }

    [Fact]
    public async Task UnknownModelFailsWithoutNetwork()
    {
        var result = await _router.SendAsync("nope",
            new JsonObject { ["model"] = "nope" }, stream: false, CancellationToken.None);
        Assert.False(result.Ok);
        Assert.Equal("model_not_found", result.ErrorCode);
        Assert.Empty(result.Attempts);
    }

    [Fact]
    public void TranslatesToAnthropicShape()
    {
        var body = Router.Translate(UpstreamProtocol.Anthropic, new JsonObject
        {
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "system", ["content"] = "rules" },
                new JsonObject { ["role"] = "user", ["content"] = "hi" }
            }
        }, "claude-x", stream: true);

        Assert.Equal("claude-x", body["model"]!.GetValue<string>());
        Assert.Equal("rules", body["system"]!.GetValue<string>());
        Assert.True(body["stream"]!.GetValue<bool>());
        Assert.Equal(4096, body["max_tokens"]!.GetValue<int>());
    }

    private static int FreePort()
    {
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
