using Microsoft.AspNetCore.Builder;
using MinuAI.Agent;
using MinuAI.Computer;
using MinuAI.Core;
using MinuAI.Core.Chat;
using MinuAI.Core.Gateway;
using MinuAI.Core.Licensing;
using MinuAI.Core.Security;
using MinuAI.Tools.Agents;
using MinuAI.Tools.Attachments;
using MinuAI.Tools.Connectors;
using MinuAI.Tools.Documents;
using MinuAI.Tools.Export;
using MinuAI.Tools.Goals;
using MinuAI.Tools.Images;
using MinuAI.Tools.Mcp;
using MinuAI.Tools.Marketplace;
using MinuAI.Tools.Memory;
using MinuAI.Tools.Projects;
using MinuAI.Tools.Scheduling;
using MinuAI.Tools.Search;
using MinuAI.Tools.Updates;
using MinuAI.Tools.Skills;
using MinuAI.Tools.Templates;
using MinuAI.Tools.Web;

namespace MinuAI.Desktop;

/// <summary>Owns the state, the router and the local gateway for the desktop app.</summary>
public sealed class AppRuntime : IAsyncDisposable
{
    public object Gate { get; } = new();
    public Store Store { get; }
    public AppState State { get; }
    public LicenseService License { get; }
    public Router Router { get; }
    public GatewayServer Gateway { get; } = new();
    public ChatStore Chats { get; }
    public ChatService Chat { get; }
    public CoworkStore CoworkStore { get; }
    public CoworkService Cowork { get; }
    public CheckpointStore Checkpoints { get; }
    public ComputerStore ComputerStore { get; }
    public ComputerService Computer { get; }
    public IComputerHost Screen { get; } = new WindowsHost();
    public ProjectStore Projects { get; }
    public MemoryStore Memory { get; }
    public SkillStore Skills { get; }
    public TemplateStore Templates { get; }
    public AttachmentStore Attachments { get; }
    public ScheduleStore Schedules { get; }
    public ScheduleService ScheduleRunner { get; }
    public GoalStore Goals { get; }
    public GoalService GoalRunner { get; }
    public ConnectorStore Connectors { get; }
    public GoogleAccountStore GoogleAccounts { get; }
    public McpServerStore Mcp { get; }
    public McpToolRunner McpTools { get; }
    public UpdateService Updates { get; } = new();
    public MarketplaceService Marketplace { get; } = new();
    public ExportService Export { get; } = new();
    public DocumentService Documents { get; } = new();
    public ImageService Images { get; }
    public WebSearchService WebSearch { get; }
    public SearchService Search { get; }
    public PlanService Planner { get; }
    public SubagentRunner Subagents { get; }
    public int ActualPort { get; private set; }

    /// <summary>Raised when a background run finishes, so the tray can notify.</summary>
    public event Action<string, bool>? Notify;

    public AppRuntime(string? dataDir = null)
    {
        Store = new Store(dataDir);
        State = Store.Load();
        License = new LicenseService(Store, State);
        Router = new Router(State, Store);
        Chats = new ChatStore(Store.DataDir);
        Chat = new ChatService(Router, Chats, Store);
        CoworkStore = new CoworkStore(Store.DataDir);
        Checkpoints = new CheckpointStore(Store.DataDir);
        Mcp = new McpServerStore(Store.DataDir);
        McpTools = new McpToolRunner(() => Mcp.All(), config => Mcp.Update(config));
        Cowork = new CoworkService(new RouterChatModel(Router), CoworkStore,
            Path.Combine(Store.DataDir, "cowork-actions.log"), Checkpoints,
            () => (State.Settings.PreToolHook, State.Settings.PostToolHook),
            async ct =>
            {
                await McpTools.EnsureAsync(ct);
                return McpTools.Names.Count > 0 ? McpTools : null;
            });
        ComputerStore = new ComputerStore(Store.DataDir);
        Computer = new ComputerService(new RouterChatModel(Router), ComputerStore, Screen,
            Path.Combine(Store.DataDir, "actions.log"));

        Projects = new ProjectStore(Store.DataDir);
        Memory = new MemoryStore(Store.DataDir);
        Skills = new SkillStore(Store.DataDir);
        Templates = new TemplateStore(Store.DataDir);
        Attachments = new AttachmentStore(Store.DataDir);
        Schedules = new ScheduleStore(Store.DataDir);
        ScheduleRunner = new ScheduleService(Schedules);
        Goals = new GoalStore(Store.DataDir);
        GoalRunner = new GoalService(Goals);
        Connectors = new ConnectorStore(Store.DataDir);
        GoogleAccounts = new GoogleAccountStore(Store.DataDir);
        Images = new ImageService(Store.DataDir);
        WebSearch = new WebSearchService
        {
            Provider = State.Settings.WebSearchProvider,
            ApiKey = Vault.Unprotect(State.Settings.WebSearchKey)
        };
        Search = new SearchService(Chats, CoworkStore, ComputerStore, Projects, () => State);
        Planner = new PlanService(new RouterChatModel(Router));
        Subagents = new SubagentRunner(new RouterChatModel(Router),
            _ => new WorkspaceTools(new Workspace(Path.GetTempPath()),
                Path.Combine(Store.DataDir, "subagent-actions.log")));

        ScheduleRunner.Runner = RunScheduleAsync;
        ScheduleRunner.Completed = (schedule, ok, report) =>
        {
            if (State.Settings.NotifyOnFinish)
                Notify?.Invoke(schedule.Title, ok);
        };
    }

    private async Task<(bool Ok, string Report)> RunScheduleAsync(
        Schedule schedule, CancellationToken ct)
    {
        string model;
        lock (Gate)
        {
            if (!string.IsNullOrWhiteSpace(schedule.Model)) model = schedule.Model;
            else model = ModelResolver.Catalog(State).FirstOrDefault()?.ModelId ?? "";
        }
        if (model.Length == 0) return (false, "model_required");

        var system = Projects.PromptFor(schedule.ProjectId) + Memory.PromptFor(schedule.ProjectId);
        var messages = new System.Text.Json.Nodes.JsonArray();
        if (system.Length > 0)
            messages.Add(new System.Text.Json.Nodes.JsonObject
            {
                ["role"] = "system",
                ["content"] = system
            });
        messages.Add(new System.Text.Json.Nodes.JsonObject
        {
            ["role"] = "user",
            ["content"] = schedule.Prompt
        });
        var reply = await new RouterChatModel(Router).CompleteAsync(model, messages, ct);
        return (reply.Ok, reply.Ok ? reply.Text : reply.ErrorCode);
    }

    public string Version => "1.0.0";

    /// <summary>"commercial" when this build requires a license, else "community".</summary>
    public string Edition => LicensePolicy.Edition;

    public string BaseUrl => "http://127.0.0.1:" + (ActualPort > 0 ? ActualPort : State.Settings.Port);

    /// <summary>Returns the key scope ("all"/"free") or null when the key is rejected.</summary>
    public string? Authorize(string? key)
    {
        if (!State.Settings.RequireKeyForLocalhost) return "all";
        if (string.IsNullOrWhiteSpace(key)) return null;
        lock (Gate)
        {
            foreach (var candidate in State.ClientKeys)
            {
                if (candidate.Revoked) continue;
                if (!ClientKeyAuth.Matches(key, candidate.Hash)) continue;
                candidate.LastUsedAt = DateTimeOffset.UtcNow;
                return string.Equals(candidate.Scope, "free", StringComparison.OrdinalIgnoreCase)
                    ? "free"
                    : "all";
            }
        }
        return null;
    }

    public void Save()
    {
        lock (Gate)
        {
            try { Store.Save(State); }
            catch (Exception ex) { Store.Log("save failed: " + ex.Message); }
        }
    }

    public async Task<int> StartGatewayAsync(Action<WebApplication> configure)
    {
        var preferred = State.Settings.Port is >= 1024 and <= 65535 ? State.Settings.Port : 20130;
        for (var offset = 0; offset < 12; offset++)
        {
            var port = preferred + offset;
            if (port > 65535) break;
            if (await Gateway.TryStartAsync(port, configure))
            {
                ActualPort = port;
                if (port != State.Settings.Port)
                {
                    lock (Gate)
                    {
                        State.Settings.Port = port;
                        Save();
                    }
                }
                return port;
            }
        }
        ActualPort = 0;
        return 0;
    }

    public async ValueTask DisposeAsync()
    {
        await ScheduleRunner.StopAsync();
        await McpTools.DisposeAsync();
        await Gateway.DisposeAsync();
        ComputerStore.Dispose();
        CoworkStore.Dispose();
        Chats.Dispose();
    }
}
