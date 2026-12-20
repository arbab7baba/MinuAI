using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using MinuAI.Core;
using MinuAI.Core.Chat;
using MinuAI.Core.Gateway;
using MinuAI.Core.Security;

namespace MinuAI.Tests;

public sealed class ChatStoreTests
{
    private static string TempDir() =>
        Path.Combine(Path.GetTempPath(), "minu-chat-" + Guid.NewGuid().ToString("n"));

    [Fact]
    public void StoresMessagesInOrder()
    {
        using var store = new ChatStore(TempDir());
        var conversation = store.Create("Hello", "gpt-test");
        var first = store.Append(conversation.Id, "user", "hi");
        var second = store.Append(conversation.Id, "assistant", "hello");

        var messages = store.Messages(conversation.Id);
        Assert.Equal(2, messages.Count);
        Assert.Equal(first.Id, messages[0].Id);
        Assert.Equal(second.Id, messages[1].Id);
    }

    [Fact]
    public void DeletingConversationRemovesMessages()
    {
        using var store = new ChatStore(TempDir());
        var conversation = store.Create("Temp", "m");
        store.Append(conversation.Id, "user", "hi");
        Assert.True(store.Delete(conversation.Id));
        Assert.Null(store.Conversation(conversation.Id));
        Assert.Empty(store.Messages(conversation.Id));
    }

    [Fact]
    public void ListsNewestFirstAndRenames()
    {
        using var store = new ChatStore(TempDir());
        var older = store.Create("Older", "m");
        Thread.Sleep(1100);
        var newer = store.Create("Newer", "m");
        Assert.Equal(newer.Id, store.Conversations()[0].Id);
        Assert.True(store.Update(older.Id, title: "Renamed"));
        Assert.Equal("Renamed", store.Conversation(older.Id)!.Title);
    }

    [Fact]
    public void DeletesASingleMessage()
    {
        using var store = new ChatStore(TempDir());
        var conversation = store.Create("Trim", "m");
        var first = store.Append(conversation.Id, "user", "one");
        var second = store.Append(conversation.Id, "assistant", "two");
        var third = store.Append(conversation.Id, "user", "three");

        Assert.False(store.DeleteMessage(conversation.Id, "msg_missing"));
        Assert.True(store.DeleteMessage(conversation.Id, second.Id));

        var messages = store.Messages(conversation.Id);
        Assert.Equal(new[] { first.Id, third.Id }, messages.Select(message => message.Id));
    }

    [Fact]
    public void UpdatesMessageInPlace()
    {
        using var store = new ChatStore(TempDir());
        var conversation = store.Create("Edit", "m");
        var other = store.Create("Other", "m");
        var message = store.Append(conversation.Id, "user", "before");

        Assert.False(store.UpdateMessage(conversation.Id, "msg_missing", "x"));
        Assert.False(store.UpdateMessage(other.Id, message.Id, "x"));
        Assert.True(store.UpdateMessage(conversation.Id, message.Id, "after"));

        var stored = Assert.Single(store.Messages(conversation.Id));
        Assert.Equal("after", stored.Content);
        Assert.Equal(message.Id, stored.Id);
    }

    [Fact]
    public void DeleteFromRemovesTheMessageAndEverythingAfterIt()
    {
        using var store = new ChatStore(TempDir());
        var conversation = store.Create("Trim", "m");
        var first = store.Append(conversation.Id, "user", "one");
        var second = store.Append(conversation.Id, "assistant", "two");
        var third = store.Append(conversation.Id, "user", "three");
        var fourth = store.Append(conversation.Id, "assistant", "four");

        Assert.Equal(3, store.DeleteFrom(conversation.Id, second.Id));
        var messages = store.Messages(conversation.Id);
        Assert.Single(messages);
        Assert.Equal(first.Id, messages[0].Id);

        Assert.Equal(0, store.DeleteFrom(conversation.Id, "msg_missing"));
        Assert.Equal(1, store.DeleteFrom(conversation.Id, first.Id));
        Assert.Empty(store.Messages(conversation.Id));
    }

    [Fact]
    public void StoresAndClearsTheRollingSummary()
    {
        using var store = new ChatStore(TempDir());
        var conversation = store.Create("Long", "m");
        var first = store.Append(conversation.Id, "user", "one");
        store.Append(conversation.Id, "assistant", "two");

        Assert.Equal(("", 0L), store.SummaryOf(conversation.Id));
        store.SetSummary(conversation.Id, "earlier talk", 12345);
        Assert.Equal(("earlier talk", 12345L), store.SummaryOf(conversation.Id));

        store.ClearSummary(conversation.Id);
        Assert.Equal(("", 0L), store.SummaryOf(conversation.Id));

        store.SetSummary(conversation.Id, "again", 1);
        Assert.True(store.UpdateMessage(conversation.Id, first.Id, "edited"));
        Assert.Equal(("", 0L), store.SummaryOf(conversation.Id));

        store.SetSummary(conversation.Id, "again", 1);
        Assert.True(store.DeleteMessage(conversation.Id, first.Id));
        Assert.Equal(("", 0L), store.SummaryOf(conversation.Id));
    }

    [Fact]
    public void UsageSinceAggregatesReportedTokensOnly()
    {
        using var store = new ChatStore(TempDir());
        var conversation = store.Create("Usage", "m");
        store.Append(conversation.Id, "assistant", "a",
            """{"provider":"p1","model":"m1","prompt":10,"completion":5}""");
        store.Append(conversation.Id, "assistant", "b",
            """{"provider":"p1","model":"m1","prompt":20,"completion":7}""");
        store.Append(conversation.Id, "assistant", "c",
            """{"provider":"p2","model":"m2","prompt":3,"completion":4}""");
        // No usage numbers: must not show up as a zero row.
        store.Append(conversation.Id, "assistant", "d", """{"provider":"p3","model":"m3"}""");
        store.Append(conversation.Id, "user", "e",
            """{"provider":"p4","model":"m4","prompt":99,"completion":99}""");

        var rows = store.UsageSince(0);
        Assert.Equal(2, rows.Count);
        var first = rows.Single(row => row.Provider == "p1");
        Assert.Equal("m1", first.Model);
        Assert.Equal(30, first.Prompt);
        Assert.Equal(12, first.Completion);
        Assert.Equal(2, first.Count);
        Assert.Equal(3, rows.Single(row => row.Provider == "p2").Prompt);
        Assert.Empty(store.UsageSince(DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds()));
    }
}

public sealed class ChatServiceTests : IAsyncLifetime
{
    private HttpListener _upstream = null!;
    private int _port;
    private CancellationTokenSource _cts = null!;
    private Task _loop = null!;
    private Store _store = null!;
    private AppState _state = null!;
    private ChatStore _chats = null!;
    private ChatService _chat = null!;

    public Task InitializeAsync()
    {
        _port = FreePort();
        _upstream = new HttpListener();
        _upstream.Prefixes.Add($"http://127.0.0.1:{_port}/");
        _upstream.Start();
        _cts = new CancellationTokenSource();
        _loop = Task.Run(LoopAsync);

        _store = new Store(Path.Combine(Path.GetTempPath(), "minu-chat-svc-" + Guid.NewGuid().ToString("n")));
        _state = new AppState();
        _state.Providers.Add(new Provider
        {
            Id = "prv_openai",
            Name = "Stub OpenAI",
            BaseUrl = $"http://127.0.0.1:{_port}/v1",
            Accounts = { new Account { Id = "a1", Secret = Vault.Protect("sk-test") } }
        });
        _state.Providers.Add(new Provider
        {
            Id = "prv_anthropic",
            Name = "Stub Anthropic",
            Protocol = UpstreamProtocol.Anthropic,
            BaseUrl = $"http://127.0.0.1:{_port}/v1",
            Accounts = { new Account { Id = "a2", Secret = Vault.Protect("sk-ant") } }
        });
        _state.Models.Add(new ModelEntry { ProviderId = "prv_openai", ModelId = "gpt-test" });
        _state.Models.Add(new ModelEntry { ProviderId = "prv_anthropic", ModelId = "claude-test" });

        _chats = new ChatStore(_store.DataDir);
        _chat = new ChatService(new Router(_state, _store), _chats, _store);
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        _chats.Dispose();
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
        string requestBody;
        using (var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
            requestBody = await reader.ReadToEndAsync();

        if (requestBody.Contains("\"stream\":false", StringComparison.Ordinal))
        {
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "application/json";
            await using var json = new StreamWriter(ctx.Response.OutputStream, new UTF8Encoding(false))
            {
                AutoFlush = true
            };
            await json.WriteAsync(
                "{\"choices\":[{\"index\":0,\"message\":{\"role\":\"assistant\",\"content\":\"stub summary\"}}]}");
            ctx.Response.Close();
            return;
        }

        ctx.Response.StatusCode = 200;
        ctx.Response.ContentType = "text/event-stream";
        await using var writer = new StreamWriter(ctx.Response.OutputStream, new UTF8Encoding(false))
        {
            AutoFlush = true
        };

        if (ctx.Request.Url!.AbsolutePath.EndsWith("/messages"))
        {
            await writer.WriteAsync(
                "data: {\"type\":\"content_block_delta\",\"delta\":{\"type\":\"text_delta\",\"text\":\"Hi\"}}\n\n");
            await writer.WriteAsync(
                "data: {\"type\":\"content_block_delta\",\"delta\":{\"type\":\"text_delta\",\"text\":\" there\"}}\n\n");
            await writer.WriteAsync("data: {\"type\":\"message_stop\"}\n\n");
        }
        else
        {
            await writer.WriteAsync(
                "data: {\"choices\":[{\"index\":0,\"delta\":{\"role\":\"assistant\",\"content\":\"Hel\"}}]}\n\n");
            await writer.WriteAsync(
                "data: {\"choices\":[{\"index\":0,\"delta\":{\"content\":\"lo\"}}]}\n\n");
            await writer.WriteAsync(
                "data: {\"choices\":[{\"index\":0,\"delta\":{}}],\"usage\":{\"prompt_tokens\":11,\"completion_tokens\":7}}\n\n");
            await writer.WriteAsync("data: [DONE]\n\n");
        }
        ctx.Response.Close();
    }

    [Fact]
    public async Task StreamsOpenAiDeltasAndPersistsBothMessages()
    {
        var conversation = _chats.Create("New chat", "gpt-test");
        var deltas = new StringBuilder();
        ChatEvent? done = null;
        await foreach (var ev in _chat.SendAsync(conversation.Id, "gpt-test", "hello", CancellationToken.None))
        {
            if (ev.Type == "delta") deltas.Append(ev.Text);
            if (ev.Type == "done") done = ev;
        }

        Assert.Equal("Hello", deltas.ToString());
        Assert.NotNull(done);
        Assert.Equal("Stub OpenAI", done!.Provider);
        var messages = _chats.Messages(conversation.Id);
        Assert.Equal(2, messages.Count);
        Assert.Equal("user", messages[0].Role);
        Assert.Equal("assistant", messages[1].Role);
        Assert.Equal("Hello", messages[1].Content);
        Assert.Equal("hello", _chats.Conversation(conversation.Id)!.Title);
    }

    [Fact]
    public async Task StreamsAnthropicDeltas()
    {
        var conversation = _chats.Create("Anthropic", "claude-test");
        var deltas = new StringBuilder();
        await foreach (var ev in _chat.SendAsync(conversation.Id, "claude-test", "hi", CancellationToken.None))
        {
            if (ev.Type == "delta") deltas.Append(ev.Text);
        }
        Assert.Equal("Hi there", deltas.ToString());
        Assert.Equal("Hi there", _chats.Messages(conversation.Id).Last().Content);
    }

    [Fact]
    public async Task CapturesUsageAndReportsIt()
    {
        var conversation = _chats.Create("Usage", "gpt-test");
        await foreach (var _ in _chat.SendAsync(conversation.Id, "gpt-test", "hello", CancellationToken.None))
        {
        }

        var assistant = _chats.Messages(conversation.Id).Last(message => message.Role == "assistant");
        var meta = JsonNode.Parse(assistant.Meta)!.AsObject();
        Assert.Equal(11, meta["prompt"]!.GetValue<int>());
        Assert.Equal(7, meta["completion"]!.GetValue<int>());

        var row = Assert.Single(_chats.UsageSince(0));
        Assert.Equal("Stub OpenAI", row.Provider);
        Assert.Equal("gpt-test", row.Model);
        Assert.Equal(11, row.Prompt);
        Assert.Equal(7, row.Completion);
        Assert.Equal(1, row.Count);
    }

    [Fact]
    public async Task CompactsLongHistoryAndEmitsContextEvent()
    {
        var conversation = _chats.Create("Long", "gpt-test");
        for (var index = 0; index < 13; index++)
            _chats.Append(conversation.Id, index % 2 == 0 ? "user" : "assistant",
                new string('x', 6000) + index);

        var events = new List<ChatEvent>();
        await foreach (var ev in _chat.SendAsync(conversation.Id, "gpt-test", "next",
            CancellationToken.None))
        {
            events.Add(ev);
        }

        Assert.Contains(events, ev => ev.Type == "context");
        var (summary, covered) = _chats.SummaryOf(conversation.Id);
        Assert.False(string.IsNullOrWhiteSpace(summary));
        Assert.Equal(2, covered);
    }

    [Fact]
    public async Task UnknownModelReportsStructuredError()
    {
        var conversation = _chats.Create("Missing", "nope");
        ChatEvent? error = null;
        await foreach (var ev in _chat.SendAsync(conversation.Id, "nope", "hi", CancellationToken.None))
        {
            if (ev.Type == "error") error = ev;
        }
        Assert.NotNull(error);
        Assert.Equal("model_not_found", error!.ErrorCode);
    }

    [Fact]
    public async Task MissingConversationFails()
    {
        ChatEvent? error = null;
        await foreach (var ev in _chat.SendAsync("missing", "gpt-test", "hi", CancellationToken.None))
        {
            if (ev.Type == "error") error = ev;
        }
        Assert.Equal("conversation_not_found", error!.ErrorCode);
    }

    [Fact]
    public async Task RegenerateStreamsWithoutAppendingTheUserMessageAgain()
    {
        var conversation = _chats.Create("New chat", "gpt-test");
        ChatEvent? start = null;
        await foreach (var ev in _chat.SendAsync(conversation.Id, "gpt-test", "hello", CancellationToken.None))
        {
            if (ev.Type == "start") start = ev;
        }
        Assert.NotNull(start);
        var first = _chats.Messages(conversation.Id);
        Assert.Equal(2, first.Count);

        Assert.Equal(1, _chats.DeleteFrom(conversation.Id, first[1].Id));

        ChatEvent? secondStart = null;
        ChatEvent? done = null;
        var deltas = new StringBuilder();
        await foreach (var ev in _chat.SendAsync(conversation.Id, "gpt-test", "hello",
                           CancellationToken.None, appendUser: false))
        {
            if (ev.Type == "start") secondStart = ev;
            if (ev.Type == "delta") deltas.Append(ev.Text);
            if (ev.Type == "done") done = ev;
        }

        Assert.Null(secondStart);
        Assert.Equal("Hello", deltas.ToString());
        Assert.NotNull(done);
        var messages = _chats.Messages(conversation.Id);
        Assert.Equal(2, messages.Count);
        Assert.Equal("user", messages[0].Role);
        Assert.Equal("assistant", messages[1].Role);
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
