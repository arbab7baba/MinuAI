using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using MinuAI.Tools.Mcp;

namespace MinuAI.Tests;

public sealed class McpHttpTests
{
    [Fact]
    public async Task TalksToAStreamableHttpServerAndKeepsTheSession()
    {
        using var server = new StubMcpServer();
        var config = new McpServerConfig
        {
            Transport = "http",
            Url = server.Url
        };

        await using var client = await McpHttpClient.StartAsync(config, CancellationToken.None);
        var tools = await client.ListToolsAsync(CancellationToken.None);
        Assert.Single(tools);
        Assert.Equal("echo", tools[0]?["name"]?.ToString());

        var result = await client.CallToolAsync("echo",
            new JsonObject { ["text"] = "hi" }, CancellationToken.None);
        Assert.Equal("hi", result["content"]?[0]?["text"]?.ToString());

        Assert.True(server.InitializeSeen);
        Assert.True(server.NotificationSeen);
        Assert.True(server.SessionHeaderSeen);
    }

    [Fact]
    public async Task ExposesServerToolsToTheAgentLoop()
    {
        using var server = new StubMcpServer();
        var configs = new List<McpServerConfig>
        {
            new() { Name = "stub server", Transport = "http", Url = server.Url }
        };
        await using var runner = new McpToolRunner(() => configs);

        await runner.RefreshAsync(CancellationToken.None);
        Assert.Contains("mcp.stub-server.echo", runner.Names);

        // Args parsed from a model reply are already attached to a parent node;
        // the runner must clone them before building the JSON-RPC request.
        var parent = new JsonObject { ["args"] = new JsonObject { ["text"] = "hey" } };
        var outcome = await runner.RunAsync("mcp.stub-server.echo",
            parent["args"]!.AsObject(), CancellationToken.None);
        Assert.True(outcome.Ok);
        Assert.Equal("hey", outcome.Text);

        var missing = await runner.RunAsync("mcp.nope.nope", new JsonObject(), CancellationToken.None);
        Assert.False(missing.Ok);
        Assert.Contains("unknown_tool", missing.Text);
    }

    [Fact]
    public async Task RunsTheOAuthFlowWhenTheServerAnswers401()
    {
        using var server = new OAuthMcpServer();
        var config = new McpServerConfig
        {
            Transport = "http",
            Url = server.McpUrl,
            UseOAuth = true
        };
        var tokens = new List<McpToken>();
        await using var client = await McpHttpClient.StartAsync(config,
            CancellationToken.None, server.ApproveAsync, tokens.Add);

        var tools = await client.ListToolsAsync(CancellationToken.None);
        Assert.Single(tools);
        Assert.Single(tokens);
        Assert.Equal("tok-1", tokens[0].AccessToken);
        Assert.True(server.RegisterSeen);
        Assert.True(server.TokenSeen);
        Assert.True(server.AuthorizedRequests > 0);
    }

    private sealed class OAuthMcpServer : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _loop;

        public string BaseUrl { get; }
        public string McpUrl => BaseUrl + "mcp";
        public bool RegisterSeen { get; private set; }
        public bool TokenSeen { get; private set; }
        public int AuthorizedRequests { get; private set; }

        public OAuthMcpServer()
        {
            var port = FreePort();
            BaseUrl = $"http://127.0.0.1:{port}/";
            _listener.Prefixes.Add(BaseUrl);
            _listener.Start();
            _loop = Task.Run(LoopAsync);
        }

        private static int FreePort()
        {
            var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        private async Task LoopAsync()
        {
            while (!_cts.IsCancellationRequested)
            {
                HttpListenerContext ctx;
                try { ctx = await _listener.GetContextAsync(); }
                catch { return; }
                _ = Task.Run(() => HandleAsync(ctx));
            }
        }

        private async Task HandleAsync(HttpListenerContext ctx)
        {
            var path = ctx.Request.Url!.AbsolutePath;
            if (path == "/mcp")
            {
                if (string.IsNullOrEmpty(ctx.Request.Headers["Authorization"]))
                {
                    ctx.Response.StatusCode = 401;
                    ctx.Response.Headers["WWW-Authenticate"] =
                        "Bearer resource_metadata=\"" + BaseUrl +
                        ".well-known/oauth-protected-resource\"";
                    ctx.Response.Close();
                    return;
                }
                AuthorizedRequests++;
                string body;
                using (var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                    body = await reader.ReadToEndAsync();
                var request = JsonNode.Parse(body)!.AsObject();
                var method = request["method"]?.ToString() ?? "";
                if (method == "notifications/initialized")
                {
                    ctx.Response.StatusCode = 202;
                    ctx.Response.Close();
                    return;
                }
                var id = request["id"]!.GetValue<int>();
                var result = method switch
                {
                    "initialize" => new JsonObject
                    {
                        ["protocolVersion"] = "2024-11-05",
                        ["capabilities"] = new JsonObject(),
                        ["serverInfo"] = new JsonObject { ["name"] = "oauth", ["version"] = "1" }
                    },
                    "tools/list" => new JsonObject
                    {
                        ["tools"] = new JsonArray(new JsonObject { ["name"] = "echo" })
                    },
                    "resources/list" => new JsonObject { ["resources"] = new JsonArray() },
                    "resources/templates/list" => new JsonObject { ["resourceTemplates"] = new JsonArray() },
                    _ => new JsonObject()
                };
                var response = new JsonObject
                {
                    ["jsonrpc"] = "2.0",
                    ["id"] = id,
                    ["result"] = result
                };
                if (method == "initialize")
                {
                    ctx.Response.StatusCode = 200;
                    ctx.Response.ContentType = "text/event-stream";
                    ctx.Response.Headers["Mcp-Session-Id"] = "oauth-session";
                    await using var writer = new StreamWriter(ctx.Response.OutputStream,
                        new UTF8Encoding(false)) { AutoFlush = true };
                    await writer.WriteAsync("event: message\ndata: " + response.ToJsonString() + "\n\n");
                }
                else
                {
                    ctx.Response.StatusCode = 200;
                    ctx.Response.ContentType = "application/json";
                    await using var writer = new StreamWriter(ctx.Response.OutputStream,
                        new UTF8Encoding(false)) { AutoFlush = true };
                    await writer.WriteAsync(response.ToJsonString());
                }
                ctx.Response.Close();
                return;
            }

            if (path == "/.well-known/oauth-protected-resource")
            {
                await WriteJsonAsync(ctx, new JsonObject
                {
                    ["resource"] = McpUrl,
                    ["authorization_servers"] = new JsonArray(BaseUrl.TrimEnd('/'))
                });
                return;
            }
            if (path == "/.well-known/oauth-authorization-server")
            {
                await WriteJsonAsync(ctx, new JsonObject
                {
                    ["issuer"] = BaseUrl.TrimEnd('/'),
                    ["authorization_endpoint"] = BaseUrl + "authorize",
                    ["token_endpoint"] = BaseUrl + "token",
                    ["registration_endpoint"] = BaseUrl + "register"
                });
                return;
            }
            if (path == "/register")
            {
                RegisterSeen = true;
                await WriteJsonAsync(ctx, new JsonObject { ["client_id"] = "client-1" });
                return;
            }
            if (path == "/authorize")
            {
                var query = ctx.Request.QueryString;
                var redirect = query["redirect_uri"] ?? "";
                var state = query["state"] ?? "";
                ctx.Response.StatusCode = 302;
                ctx.Response.Headers["Location"] =
                    redirect + "?code=code-1&state=" + Uri.EscapeDataString(state);
                ctx.Response.Close();
                return;
            }
            if (path == "/token")
            {
                TokenSeen = true;
                await WriteJsonAsync(ctx, new JsonObject
                {
                    ["access_token"] = "tok-1",
                    ["token_type"] = "Bearer",
                    ["expires_in"] = 3600
                });
                return;
            }

            ctx.Response.StatusCode = 404;
            ctx.Response.Close();
        }

        private static async Task WriteJsonAsync(HttpListenerContext ctx, JsonObject json)
        {
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "application/json";
            await using var writer = new StreamWriter(ctx.Response.OutputStream,
                new UTF8Encoding(false)) { AutoFlush = true };
            await writer.WriteAsync(json.ToJsonString());
            ctx.Response.Close();
        }

        /// <summary>Plays the browser: follows the authorize redirect to the callback.</summary>
        public Task ApproveAsync(string url)
        {
            // A real browser returns control immediately; the callback response is
            // only written once McpOAuth reaches WaitForCodeAsync, so this must not
            // block the caller waiting for the body.
            _ = Task.Run(async () =>
            {
                try
                {
                    using var http = new HttpClient(
                        new HttpClientHandler { AllowAutoRedirect = true });
                    using var _ = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
                }
                catch
                {
                }
            });
            return Task.CompletedTask;
        }

        public void Dispose()
        {
            _cts.Cancel();
            try { _listener.Stop(); } catch { }
            try { _loop.Wait(2000); } catch { }
        }
    }

    private sealed class StubMcpServer : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _loop;
        private const string Session = "sess-123";

        public string Url { get; }
        public bool InitializeSeen { get; private set; }
        public bool NotificationSeen { get; private set; }
        public bool SessionHeaderSeen { get; private set; }

        public StubMcpServer()
        {
            var port = FreePort();
            Url = $"http://127.0.0.1:{port}/mcp";
            _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            _listener.Start();
            _loop = Task.Run(LoopAsync);
        }

        private static int FreePort()
        {
            var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        private async Task LoopAsync()
        {
            while (!_cts.IsCancellationRequested)
            {
                HttpListenerContext ctx;
                try { ctx = await _listener.GetContextAsync(); }
                catch { return; }
                _ = Task.Run(() => HandleAsync(ctx));
            }
        }

        private async Task HandleAsync(HttpListenerContext ctx)
        {
            string body;
            using (var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                body = await reader.ReadToEndAsync();
            var request = JsonNode.Parse(body)!.AsObject();
            var method = request["method"]?.ToString() ?? "";

            if (ctx.Request.Headers["Mcp-Session-Id"] == Session) SessionHeaderSeen = true;

            if (method == "notifications/initialized")
            {
                NotificationSeen = true;
                ctx.Response.StatusCode = 202;
                ctx.Response.Close();
                return;
            }

            var id = request["id"]!.GetValue<int>();
            JsonObject result = method switch
            {
                "initialize" => new JsonObject
                {
                    ["protocolVersion"] = "2024-11-05",
                    ["capabilities"] = new JsonObject(),
                    ["serverInfo"] = new JsonObject { ["name"] = "stub", ["version"] = "1" }
                },
                "tools/list" => new JsonObject
                {
                    ["tools"] = new JsonArray
                    {
                        new JsonObject { ["name"] = "echo", ["description"] = "Echo text" }
                    }
                },
                "resources/list" => new JsonObject { ["resources"] = new JsonArray() },
                "resources/templates/list" => new JsonObject { ["resourceTemplates"] = new JsonArray() },
                "tools/call" => new JsonObject
                {
                    ["content"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["type"] = "text",
                            ["text"] = request["params"]?["arguments"]?["text"]?.ToString() ?? ""
                        }
                    }
                },
                _ => new JsonObject()
            };
            var response = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id,
                ["result"] = result
            };

            if (method == "initialize")
            {
                InitializeSeen = true;
                ctx.Response.StatusCode = 200;
                ctx.Response.ContentType = "text/event-stream";
                ctx.Response.Headers["Mcp-Session-Id"] = Session;
                await using var writer = new StreamWriter(ctx.Response.OutputStream, new UTF8Encoding(false))
                {
                    AutoFlush = true
                };
                await writer.WriteAsync("event: message\ndata: " + response.ToJsonString() + "\n\n");
            }
            else
            {
                ctx.Response.StatusCode = 200;
                ctx.Response.ContentType = "application/json";
                await using var writer = new StreamWriter(ctx.Response.OutputStream, new UTF8Encoding(false))
                {
                    AutoFlush = true
                };
                await writer.WriteAsync(response.ToJsonString());
            }
            ctx.Response.Close();
        }

        public void Dispose()
        {
            _cts.Cancel();
            try { _listener.Stop(); } catch { }
            try { _loop.Wait(2000); } catch { }
        }
    }
}
