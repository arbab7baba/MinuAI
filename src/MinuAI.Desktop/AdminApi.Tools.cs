using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using MinuAI.Agent;
using MinuAI.Core;
using MinuAI.Core.Gateway;
using MinuAI.Core.Security;
using MinuAI.Tools.Agents;
using MinuAI.Tools.Browser;
using MinuAI.Tools.Documents;
using MinuAI.Tools.Goals;
using MinuAI.Tools.Mcp;
using MinuAI.Tools.Parity;
using MinuAI.Tools.Voice;

namespace MinuAI.Desktop;

public sealed partial class AdminApi
{
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _goalRuns = new();
    private int _folderPickerBusy;

    private void MapTools(WebApplication app)
    {
        app.MapGet("/admin/api/parity", (Delegate)Parity);
        app.MapPost("/admin/api/tools/generate", (Delegate)GenerateDocument);
        app.MapPost("/admin/api/tools/visualize", (Delegate)GenerateVisualization);
        app.MapGet("/admin/api/tools/files", (Delegate)ToolFiles);
        app.MapGet("/admin/api/files", (Delegate)DownloadFile);

        app.MapPost("/admin/api/chat/conversations/{id}/export", (Delegate)ExportConversation);
        app.MapGet("/admin/api/chat/conversations/{id}/attachments", (Delegate)ListAttachments);
        app.MapPost("/admin/api/chat/conversations/{id}/attachments", (Delegate)UploadAttachment);
        app.MapDelete("/admin/api/attachments/{id}", (Delegate)DeleteAttachment);
        app.MapGet("/admin/api/attachments/{id}/text", (Delegate)AttachmentText);

        app.MapGet("/admin/api/search", (Delegate)GlobalSearch);

        app.MapGet("/admin/api/projects", (Delegate)Projects);
        app.MapPost("/admin/api/projects", (Delegate)SaveProject);
        app.MapDelete("/admin/api/projects/{id}", (Delegate)DeleteProject);
        app.MapGet("/admin/api/projects/{id}/context", (Delegate)ProjectContext);
        app.MapPost("/admin/api/projects/{id}/context", (Delegate)SaveProjectContext);
        app.MapGet("/admin/api/projects/{id}/agents", (Delegate)ProjectAgents);

        app.MapGet("/admin/api/memory", (Delegate)MemoryEntries);
        app.MapPost("/admin/api/memory", (Delegate)AddMemory);
        app.MapPut("/admin/api/memory/{id}", (Delegate)UpdateMemory);
        app.MapDelete("/admin/api/memory/{id}", (Delegate)DeleteMemory);

        app.MapGet("/admin/api/skills", (Delegate)Skills);
        app.MapPost("/admin/api/skills", (Delegate)CreateSkill);
        app.MapGet("/admin/api/skills/{id}", (Delegate)SkillDetail);
        app.MapPut("/admin/api/skills/{id}", (Delegate)UpdateSkill);
        app.MapDelete("/admin/api/skills/{id}", (Delegate)DeleteSkill);

        app.MapGet("/admin/api/templates", (Delegate)Templates);
        app.MapPost("/admin/api/templates", (Delegate)CreateTemplate);
        app.MapDelete("/admin/api/templates/{id}", (Delegate)DeleteTemplate);
        app.MapPost("/admin/api/templates/{id}/use", (Delegate)UseTemplate);

        app.MapGet("/admin/api/schedules", (Delegate)Schedules);
        app.MapPost("/admin/api/schedules", (Delegate)CreateSchedule);
        app.MapPut("/admin/api/schedules/{id}", (Delegate)UpdateSchedule);
        app.MapDelete("/admin/api/schedules/{id}", (Delegate)DeleteSchedule);
        app.MapPost("/admin/api/schedules/{id}/run", (Delegate)RunSchedule);

        app.MapGet("/admin/api/goals", (Delegate)Goals);
        app.MapPost("/admin/api/goals", (Delegate)CreateGoal);
        app.MapGet("/admin/api/goals/{id}", (Delegate)GoalDetail);
        app.MapPost("/admin/api/goals/{id}/run", (Delegate)RunGoal);
        app.MapPost("/admin/api/goals/{id}/stop", (Delegate)StopGoal);
        app.MapDelete("/admin/api/goals/{id}", (Delegate)DeleteGoal);

        app.MapPost("/admin/api/plan", (Delegate)Plan);
        app.MapPost("/admin/api/subagents", (Delegate)RunSubagents);

        app.MapGet("/admin/api/web/search", (Delegate)WebSearch);
        app.MapPost("/admin/api/settings/web", (Delegate)SaveWebSearch);
        app.MapPost("/admin/api/images", (Delegate)GenerateImage);

        app.MapGet("/admin/api/mcp", (Delegate)McpServers);
        app.MapPost("/admin/api/mcp", (Delegate)CreateMcpServer);
        app.MapDelete("/admin/api/mcp/{id}", (Delegate)DeleteMcpServer);
        app.MapPost("/admin/api/mcp/{id}/test", (Delegate)TestMcpServer);
        app.MapPost("/admin/api/mcp/refresh", (Delegate)RefreshMcpTools);

        app.MapGet("/admin/api/connectors", (Delegate)Connectors);
        app.MapPost("/admin/api/connectors", (Delegate)CreateConnector);
        app.MapDelete("/admin/api/connectors/{id}", (Delegate)DeleteConnector);
        app.MapPost("/admin/api/connectors/{id}/call", (Delegate)CallConnector);

        app.MapGet("/admin/api/browser/tabs", (Delegate)BrowserTabs);
        app.MapGet("/admin/api/browser/detect", (Delegate)BrowserDetect);
        app.MapGet("/admin/api/browser/status", (Delegate)BrowserStatus);
        app.MapPost("/admin/api/browser/launch", (Delegate)LaunchBrowser);
        app.MapPost("/admin/api/browser/action", (Delegate)BrowserAction);

        app.MapGet("/admin/api/voice", (Delegate)VoiceInfo);
        app.MapPost("/admin/api/voice/speak", (Delegate)VoiceSpeak);
        app.MapPost("/admin/api/voice/wav", (Delegate)VoiceWav);
        app.MapPost("/admin/api/voice/listen", (Delegate)VoiceListen);
        app.MapPost("/admin/api/voice/recognize", (Delegate)VoiceRecognize);

        app.MapGet("/admin/api/cowork/runs/{id}/changes", (Delegate)CoworkChanges);
        app.MapGet("/admin/api/chat/conversations/{id}/changes", (Delegate)ChatChanges);
        app.MapPost("/admin/api/checkpoints/{id}/revert", (Delegate)RevertCheckpoint);
        app.MapPost("/admin/api/shell/run", (Delegate)RunTerminalCommand);
        app.MapGet("/admin/api/git/status", (Delegate)GitStatusOf);
        app.MapGet("/admin/api/git/diff", (Delegate)GitDiffOf);
        app.MapGet("/admin/api/git/branches", (Delegate)GitBranchesOf);
        app.MapPost("/admin/api/git/branch", (Delegate)GitCheckoutBranch);
        app.MapPost("/admin/api/git/commit", (Delegate)GitCommitChanges);
        app.MapPost("/admin/api/git/restore", (Delegate)GitRestoreFile);
        app.MapPost("/admin/api/host/pick-folder", (Delegate)PickFolder);
        app.MapGet("/admin/api/usage", (Delegate)UsageReport);
        app.MapGet("/admin/api/update/check", (Delegate)UpdateCheckNow);
        app.MapPost("/admin/api/update/download", (Delegate)DownloadUpdate);
        app.MapPost("/admin/api/update/apply", (Delegate)ApplyUpdate);
        app.MapGet("/admin/api/marketplace", (Delegate)MarketplaceIndex);
        app.MapPost("/admin/api/marketplace/install", (Delegate)InstallMarketplaceSkill);

        app.MapGet("/admin/api/google/accounts", (Delegate)GoogleAccountsList);
        app.MapPost("/admin/api/google/config", (Delegate)GoogleAccountsConfig);
        app.MapPost("/admin/api/google/login", (Delegate)GoogleAccountsLogin);
        app.MapPost("/admin/api/google/switch", (Delegate)GoogleAccountsSwitch);
        app.MapDelete("/admin/api/google/accounts/{id}", (Delegate)GoogleAccountsRemove);
    }

    private IResult GoogleAccountsList(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        return Results.Json(new
        {
            clientIdConfigured = _rt.GoogleAccounts.ClientIdConfigured,
            active = _rt.GoogleAccounts.Active(),
            accounts = _rt.GoogleAccounts.List()
        });
    }

    private async Task<IResult> GoogleAccountsConfig(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var clientId = body.Str("clientId").Trim();
        var clientSecret = body.ContainsKey("clientSecret") ? body.Str("clientSecret") : null;
        _rt.GoogleAccounts.SaveConfig(clientId, clientSecret);
        return Results.Json(new
        {
            ok = true,
            clientIdConfigured = _rt.GoogleAccounts.ClientIdConfigured
        });
    }

    private async Task<IResult> GoogleAccountsLogin(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        if (!_rt.GoogleAccounts.ClientIdConfigured)
            return Results.Json(new { ok = false, error = "google_client_id_required" }, statusCode: 400);

        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        var redirectUri = new UriBuilder(Uri.UriSchemeHttp, "127.0.0.1", port, "/oauth/callback").Uri.AbsoluteUri;
        var prefix = new UriBuilder(Uri.UriSchemeHttp, "127.0.0.1", port, "/oauth/callback/").Uri.AbsoluteUri;
        var (verifier, challenge) = GoogleAccountStore.GeneratePkce();
        var state = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var authUrl = GoogleAccountStore.BuildAuthorizationUrl(
            _rt.GoogleAccounts.ClientId, redirectUri, state, challenge);

        using var http = new System.Net.HttpListener();
        http.Prefixes.Add(prefix);
        http.Start();

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(authUrl)
            {
                UseShellExecute = true
            });
        }
        catch
        {
            // UI can still open authUrl manually if the OS browser cannot be launched.
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        var getCtx = http.GetContextAsync();
        var completed = await Task.WhenAny(getCtx, Task.Delay(Timeout.Infinite, timeout.Token));
        if (completed != getCtx)
            return Results.Json(new { ok = false, error = "google_login_timeout", authUrl }, statusCode: 408);

        var callbackCtx = await getCtx;
        var query = callbackCtx.Request.QueryString;
        var returnedState = query["state"] ?? "";
        var code = query["code"] ?? "";
        var oauthError = query["error"] ?? "";

        var okHtml = string.IsNullOrEmpty(oauthError) && !string.IsNullOrEmpty(code) && returnedState == state;
        var html = okHtml
            ? "<html><meta charset='utf-8'><body dir='rtl' style='font-family:sans-serif;text-align:center;padding:40px'><h2>ورود با موفقیت انجام شد</h2><p>می‌توانید این تب را ببندید و به MinuAI برگردید.</p></body></html>"
            : "<html><meta charset='utf-8'><body dir='rtl' style='font-family:sans-serif;text-align:center;padding:40px'><h2>ورود انجام نشد</h2><p>می‌توانید این تب را ببندید و دوباره تلاش کنید.</p></body></html>";
        var htmlBytes = Encoding.UTF8.GetBytes(html);
        callbackCtx.Response.ContentType = "text/html; charset=utf-8";
        callbackCtx.Response.ContentLength64 = htmlBytes.Length;
        await callbackCtx.Response.OutputStream.WriteAsync(htmlBytes, ctx.RequestAborted);
        callbackCtx.Response.Close();

        if (!string.IsNullOrEmpty(oauthError))
            return Results.Json(new { ok = false, error = "google_oauth_" + oauthError }, statusCode: 400);
        if (returnedState != state || string.IsNullOrEmpty(code))
            return Results.Json(new { ok = false, error = "google_state_invalid" }, statusCode: 400);

        var (ok, account, error) = await _rt.GoogleAccounts.ExchangeCodeAsync(
            code, redirectUri, verifier, ctx.RequestAborted);
        return ok
            ? Results.Json(new
            {
                ok = true,
                account,
                active = _rt.GoogleAccounts.Active(),
                accounts = _rt.GoogleAccounts.List()
            })
            : Results.Json(new { ok = false, error }, statusCode: 400);
    }

    private async Task<IResult> GoogleAccountsSwitch(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var id = body.Str("id").Trim();
        var ok = _rt.GoogleAccounts.SwitchTo(id);
        return ok
            ? Results.Json(new
            {
                ok = true,
                active = _rt.GoogleAccounts.Active(),
                accounts = _rt.GoogleAccounts.List()
            })
            : Results.Json(new { ok = false, error = "account_not_found" }, statusCode: 404);
    }

    private IResult GoogleAccountsRemove(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        var ok = _rt.GoogleAccounts.Remove(id);
        return ok
            ? Results.Json(new
            {
                ok = true,
                active = _rt.GoogleAccounts.Active(),
                accounts = _rt.GoogleAccounts.List()
            })
            : Results.Json(new { ok = false, error = "account_not_found" }, statusCode: 404);
    }

    private IResult UsageReport(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        var days = int.TryParse(ctx.Request.Query["days"], out var parsed)
            ? Math.Clamp(parsed, 1, 365) : 30;
        var since = DateTimeOffset.UtcNow.AddDays(-days).ToUnixTimeSeconds();
        var rows = _rt.Chats.UsageSince(since);
        return Results.Json(new
        {
            days,
            totals = new
            {
                prompt = rows.Sum(row => row.Prompt),
                completion = rows.Sum(row => row.Completion),
                requests = rows.Sum(row => row.Count)
            },
            rows
        });
    }

    private async Task<IResult> UpdateCheckNow(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        var settings = _rt.State.Settings;
        var feed = ctx.Request.Query["feed"].ToString();
        var key = ctx.Request.Query["key"].ToString();
        if (feed.Length == 0) feed = settings.UpdateFeedUrl;
        if (key.Length == 0) key = settings.UpdatePublicKey;
        var check = await _rt.Updates.CheckAsync(feed, key, _rt.Version, ctx.RequestAborted);
        return Results.Json(check);
    }

    private async Task<IResult> DownloadUpdate(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var url = body.Str("url").Trim();
        var sha256 = body.Str("sha256").Trim();
        if (url.Length == 0 || sha256.Length == 0)
            return Results.Json(new { error = "update_manifest_invalid" }, statusCode: 400);
        var result = await _rt.Updates.DownloadAsync(url, sha256, ctx.RequestAborted);
        return Results.Json(new { ok = result.Ok, path = result.Path, error = result.Error });
    }

    private async Task<IResult> ApplyUpdate(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        if (!body.Bool("confirm"))
            return Results.Json(new { error = "update_confirm_required" }, statusCode: 400);
        var url = body.Str("url").Trim();
        var sha256 = body.Str("sha256").Trim();
        if (url.Length == 0 || sha256.Length == 0)
            return Results.Json(new { error = "update_manifest_invalid" }, statusCode: 400);

        var download = await _rt.Updates.DownloadAsync(url, sha256, ctx.RequestAborted);
        if (!download.Ok)
            return Results.Json(new { ok = false, error = download.Error }, statusCode: 400);

        try
        {
            var directory = Path.GetDirectoryName(Environment.ProcessPath) ?? "";
            var arguments = "--silent" +
                (directory.Length > 0 ? " --dir \"" + directory + "\"" : "");
            Process.Start(new ProcessStartInfo(download.Path, arguments)
            {
                UseShellExecute = true
            });
            return Results.Json(new { ok = true, started = true, path = download.Path });
        }
        catch (Exception ex)
        {
            return Results.Json(new { ok = false, error = "update_apply_failed: " + ex.Message },
                statusCode: 400);
        }
    }

    private async Task<IResult> MarketplaceIndex(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        var url = ctx.Request.Query["url"].ToString();
        if (url.Length == 0) url = _rt.State.Settings.MarketplaceUrl;
        var key = ctx.Request.Query["key"].ToString();
        if (key.Length == 0) key = _rt.State.Settings.MarketplacePublicKey;
        var index = await _rt.Marketplace.IndexAsync(url, key, ctx.RequestAborted);
        return Results.Json(new { ok = index.Ok, error = index.Error, skills = index.Skills });
    }

    private async Task<IResult> InstallMarketplaceSkill(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var url = body.Str("url").Trim();
        if (url.Length == 0) url = _rt.State.Settings.MarketplaceUrl;
        var key = body.Str("key").Trim();
        if (key.Length == 0) key = _rt.State.Settings.MarketplacePublicKey;
        var id = body.Str("id").Trim();
        if (id.Length == 0)
            return Results.Json(new { error = "marketplace_skill_required" }, statusCode: 400);
        var result = await _rt.Marketplace.InstallAsync(url, key, id, _rt.Skills,
            ctx.RequestAborted);
        return Results.Json(new { ok = result.Ok, error = result.Error, skill = result.Skill });
    }

    // ---------- changes, terminal, git ----------

    private IResult CoworkChanges(HttpContext ctx, string id)
    {
        if (!Guard(ctx, false)) return Deny();
        if (_rt.CoworkStore.Run(id) is null)
            return Results.Json(new { error = "run_not_found" }, statusCode: 404);
        return Results.Json(new { changes = ChangesOf(id) });
    }

    private IResult ChatChanges(HttpContext ctx, string id)
    {
        if (!Guard(ctx, false)) return Deny();
        if (_rt.Chats.Conversation(id) is null)
            return Results.Json(new { error = "conversation_not_found" }, statusCode: 404);
        return Results.Json(new { changes = ChangesOf(id) });
    }

    private object[] ChangesOf(string ownerId) =>
        _rt.Checkpoints.List(ownerId).Select(entry => (object)new
        {
            entry.Id,
            entry.TaskId,
            entry.Path,
            entry.Created,
            entry.OldBytes,
            entry.NewBytes,
            entry.Added,
            entry.Removed,
            entry.Diff,
            entry.At,
            entry.Reverted
        }).ToArray();

    private IResult RevertCheckpoint(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        var (ok, error) = _rt.Checkpoints.Revert(id);
        return ok
            ? Results.Json(new { ok = true })
            : Results.Json(new { error }, statusCode: 400);
    }

    private IResult PickFolder(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        if (Interlocked.CompareExchange(ref _folderPickerBusy, 1, 0) != 0)
            return Results.Json(new { path = string.Empty, busy = true });
        string? picked = null;
        try
        {
            var thread = new Thread(() =>
            {
                using var dialog = new System.Windows.Forms.FolderBrowserDialog
                {
                    Description = "Choose the workspace folder",
                    UseDescriptionForTitle = true,
                    ShowNewFolderButton = true
                };
                if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                    picked = dialog.SelectedPath;
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            thread.Join(TimeSpan.FromMinutes(5));
        }
        finally
        {
            Interlocked.Exchange(ref _folderPickerBusy, 0);
        }
        return Results.Json(new { path = picked ?? string.Empty });
    }

    private async Task<IResult> RunTerminalCommand(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var workspace = body.Str("workspace").Trim();
        var command = body.Str("command").Trim();
        if (command.Length == 0)
            return Results.Json(new { error = "empty_command" }, statusCode: 400);
        if (_rt.State.Settings.FileAccessLevel == "readonly")
            return Results.Json(new { error = "readonly_mode" }, statusCode: 403);
        if (!Workspace.TryOpen(workspace, out var folder, out var error))
            return Results.Json(new { error }, statusCode: 400);

        var started = DateTimeOffset.UtcNow;
        var (ok, text) = await ShellRunner.RunAsync(folder.Root, command, ctx.RequestAborted, 120);
        var elapsed = (long)(DateTimeOffset.UtcNow - started).TotalMilliseconds;
        LogTerminal(folder.Root, command, ok, elapsed);
        return Results.Json(new { ok, output = text, ms = elapsed });
    }

    private async Task<IResult> GitStatusOf(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        var workspace = ctx.Request.Query["workspace"].ToString();
        if (!Workspace.TryOpen(workspace, out var folder, out var error))
            return Results.Json(new { error }, statusCode: 400);
        var (available, branch, entries, gitError) =
            await GitStatus.ReadAsync(folder.Root, ctx.RequestAborted);
        return Results.Json(new
        {
            available,
            branch,
            error = gitError,
            entries = entries.Select(entry => new { code = entry.Code, path = entry.Path })
        });
    }

    private async Task<IResult> GitDiffOf(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        var workspace = ctx.Request.Query["workspace"].ToString();
        var path = ctx.Request.Query["path"].ToString();
        var staged = string.Equals(ctx.Request.Query["staged"], "true", StringComparison.OrdinalIgnoreCase);
        if (!Workspace.TryOpen(workspace, out var folder, out var error))
            return Results.Json(new { error }, statusCode: 400);
        var result = await GitStatus.DiffAsync(
            folder.Root,
            string.IsNullOrWhiteSpace(path) ? null : path,
            staged,
            ctx.RequestAborted);
        return Results.Json(new
        {
            available = result.Available,
            ok = result.Ok,
            diff = result.Output,
            error = result.Error
        }, statusCode: result.Ok || !result.Available ? 200 : 400);
    }

    private async Task<IResult> GitBranchesOf(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        var workspace = ctx.Request.Query["workspace"].ToString();
        if (!Workspace.TryOpen(workspace, out var folder, out var error))
            return Results.Json(new { error }, statusCode: 400);
        var (available, branches, gitError) =
            await GitStatus.BranchesAsync(folder.Root, ctx.RequestAborted);
        return Results.Json(new
        {
            available,
            error = gitError,
            branches = branches.Select(b => new { name = b.Name, current = b.Current })
        });
    }

    private async Task<IResult> GitCheckoutBranch(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var workspace = body.Str("workspace").Trim();
        var name = body.Str("name").Trim();
        var create = body.Bool("create");
        if (_rt.State.Settings.FileAccessLevel == "readonly")
            return Results.Json(new { error = "readonly_mode" }, statusCode: 403);
        if (!Workspace.TryOpen(workspace, out var folder, out var error))
            return Results.Json(new { error }, statusCode: 400);
        var result = await GitStatus.CheckoutAsync(folder.Root, name, create, ctx.RequestAborted);
        return Results.Json(new
        {
            available = result.Available,
            ok = result.Ok,
            output = result.Output,
            error = result.Error
        }, statusCode: result.Ok ? 200 : 400);
    }

    private async Task<IResult> GitCommitChanges(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var workspace = body.Str("workspace").Trim();
        var message = body.Str("message").Trim();
        var stageAll = body.Bool("stageAll");
        var paths = new List<string>();
        if (body["paths"] is System.Text.Json.Nodes.JsonArray arr)
        {
            foreach (var node in arr)
            {
                var item = node?.ToString().Trim();
                if (!string.IsNullOrEmpty(item)) paths.Add(item);
            }
        }
        if (_rt.State.Settings.FileAccessLevel == "readonly")
            return Results.Json(new { error = "readonly_mode" }, statusCode: 403);
        if (!Workspace.TryOpen(workspace, out var folder, out var error))
            return Results.Json(new { error }, statusCode: 400);
        var result = await GitStatus.CommitAsync(
            folder.Root, message, paths.Count > 0 ? paths : null, stageAll, ctx.RequestAborted);
        return Results.Json(new
        {
            available = result.Available,
            ok = result.Ok,
            output = result.Output,
            error = result.Error
        }, statusCode: result.Ok ? 200 : 400);
    }

    private async Task<IResult> GitRestoreFile(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var workspace = body.Str("workspace").Trim();
        var path = body.Str("path").Trim();
        if (_rt.State.Settings.FileAccessLevel == "readonly")
            return Results.Json(new { error = "readonly_mode" }, statusCode: 403);
        if (!Workspace.TryOpen(workspace, out var folder, out var error))
            return Results.Json(new { error }, statusCode: 400);
        var result = await GitStatus.RestoreAsync(folder.Root, path, ctx.RequestAborted);
        return Results.Json(new
        {
            available = result.Available,
            ok = result.Ok,
            output = result.Output,
            error = result.Error
        }, statusCode: result.Ok ? 200 : 400);
    }

    private void LogTerminal(string root, string command, bool ok, long ms)
    {
        try
        {
            var path = Path.Combine(_rt.Store.DataDir, "terminal-actions.log");
            var line = $"{DateTimeOffset.UtcNow:O}\tok={ok}\t{ms}ms\t{root}\t" +
                       (command.Length > 200 ? command[..200] : command);
            File.AppendAllText(path, line + Environment.NewLine, new UTF8Encoding(false));
        }
        catch
        {
            // logging must never break the request
        }
    }

    // ---------- parity ----------

    private IResult Parity(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        var rows = ParityCatalog.Rows.Select(row => new
        {
            row.Id,
            row.Fa,
            row.En,
            status = ParityCatalog.StatusKey(row.Status),
            row.ReasonFa,
            row.ReasonEn,
            row.Route
        }).ToArray();
        return Results.Json(new
        {
            rows,
            summary = new
            {
                total = rows.Length,
                done = rows.Count(r => r.status == "done"),
                partial = rows.Count(r => r.status == "partial"),
                needsKey = rows.Count(r => r.status == "needsKey"),
                impossible = rows.Count(r => r.status == "impossible")
            }
        });
    }

    // ---------- documents ----------

    private async Task<IResult> GenerateDocument(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var result = _rt.Documents.Generate(body.Str("kind"), body.Str("title"),
            body.Str("body"), Path.Combine(_rt.Store.DataDir, "documents"));
        return Results.Json(new
        {
            result.Ok,
            result.Kind,
            result.Verify,
            result.Error,
            path = result.Ok ? Relative(result.Path) : ""
        });
    }

    private async Task<IResult> GenerateVisualization(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var dir = Path.Combine(_rt.Store.DataDir, "documents");
        Directory.CreateDirectory(dir);
        var bytes = VisualizationService.Build(body.Str("title"), body.Str("body"),
            body.Str("language", _rt.State.Settings.Language) != "en");
        var path = Path.Combine(dir, "chart-" + DateTimeOffset.Now.ToString("yyyyMMdd-HHmmss",
            System.Globalization.CultureInfo.InvariantCulture) + ".html");
        File.WriteAllBytes(path, bytes);
        return Results.Json(new { ok = true, path = Relative(path), bytes = bytes.Length });
    }

    private IResult ToolFiles(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        var root = _rt.Store.DataDir;
        var files = new List<object>();
        foreach (var folder in new[] { "documents", "exports", "images" })
        {
            var dir = Path.Combine(root, folder);
            if (!Directory.Exists(dir)) continue;
            foreach (var file in Directory.EnumerateFiles(dir).OrderByDescending(File.GetLastWriteTimeUtc))
            {
                var info = new FileInfo(file);
                files.Add(new
                {
                    name = info.Name,
                    folder,
                    size = info.Length,
                    modified = new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeSeconds(),
                    path = Relative(file)
                });
            }
        }
        return Results.Json(new { files });
    }

    private IResult DownloadFile(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        var requested = ctx.Request.Query["path"].ToString();
        var full = ResolveDataPath(requested);
        if (full is null || !File.Exists(full)) return Results.NotFound();
        var contentType = Path.GetExtension(full).ToLowerInvariant() switch
        {
            ".pdf" => "application/pdf",
            ".html" => "text/html; charset=utf-8",
            ".md" => "text/markdown; charset=utf-8",
            ".png" => "image/png",
            ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            ".pptx" => "application/vnd.openxmlformats-officedocument.presentationml.presentation",
            _ => "application/octet-stream"
        };
        return Results.File(full, contentType, Path.GetFileName(full));
    }

    private string Relative(string full) =>
        Path.GetRelativePath(_rt.Store.DataDir, full).Replace('\\', '/');

    private string? ResolveDataPath(string relative)
    {
        if (string.IsNullOrWhiteSpace(relative)) return null;
        var root = Path.GetFullPath(_rt.Store.DataDir);
        var candidate = Path.GetFullPath(Path.Combine(root, relative.Replace('/', '\\')));
        return candidate.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            ? candidate
            : null;
    }

    // ---------- export ----------

    private async Task<IResult> ExportConversation(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var conversation = _rt.Chats.Conversation(id);
        if (conversation is null)
            return Results.Json(new { error = "conversation_not_found" }, statusCode: 404);
        var persian = _rt.State.Settings.Language != "en";
        var result = _rt.Export.Export(conversation, _rt.Chats.Messages(id),
            body.Str("format", "md"), persian);
        var path = _rt.Export.Save(_rt.Store.DataDir, result);
        return Results.Json(new
        {
            ok = true,
            path = Relative(path),
            fileName = result.FileName,
            bytes = result.Bytes.Length
        });
    }

    // ---------- attachments ----------

    private IResult ListAttachments(HttpContext ctx, string id)
    {
        if (!Guard(ctx, false)) return Deny();
        var items = _rt.Attachments.List(id).Select(a => new
        {
            a.Id,
            a.Name,
            a.Kind,
            a.Size,
            a.Note,
            textLength = _rt.Attachments.Text(a.Id).Length
        }).ToArray();
        return Results.Json(new { attachments = items });
    }

    private async Task<IResult> UploadAttachment(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        if (_rt.Chats.Conversation(id) is null)
            return Results.Json(new { error = "conversation_not_found" }, statusCode: 404);
        var body = await Body(ctx);
        var name = body.Str("name", "file.bin");
        var base64 = body.Str("base64");
        if (base64.Length == 0)
            return Results.Json(new { error = "file_required" }, statusCode: 400);
        byte[] bytes;
        try { bytes = Convert.FromBase64String(base64); }
        catch { return Results.Json(new { error = "invalid_base64" }, statusCode: 400); }
        try
        {
            var attachment = _rt.Attachments.Save(id, name, bytes);
            return Results.Json(new
            {
                attachment = new
                {
                    attachment.Id,
                    attachment.Name,
                    attachment.Kind,
                    attachment.Size,
                    attachment.Note,
                    textLength = _rt.Attachments.Text(attachment.Id).Length
                }
            });
        }
        catch (InvalidOperationException ex)
        {
            return Results.Json(new { error = ex.Message }, statusCode: 400);
        }
    }

    private IResult DeleteAttachment(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        return Results.Json(new { ok = _rt.Attachments.Delete(id) });
    }

    private IResult AttachmentText(HttpContext ctx, string id)
    {
        if (!Guard(ctx, false)) return Deny();
        var attachment = _rt.Attachments.Get(id);
        if (attachment is null)
            return Results.Json(new { error = "not_found" }, statusCode: 404);
        return Results.Json(new
        {
            attachment.Id,
            attachment.Name,
            attachment.Kind,
            text = _rt.Attachments.Text(id)
        });
    }

    // ---------- search ----------

    private IResult GlobalSearch(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        var query = ctx.Request.Query["q"].ToString();
        var hits = _rt.Search.Search(query).Select(h => new
        {
            h.Source,
            h.Title,
            h.Snippet,
            h.Route,
            h.CreatedAt
        }).ToArray();
        return Results.Json(new { query, hits });
    }

    // ---------- projects ----------

    private IResult Projects(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        var items = _rt.Projects.All().Select(ProjectView).ToArray();
        return Results.Json(new { projects = items });
    }

    private object ProjectView(MinuAI.Tools.Projects.Project project) => new
    {
        project.Id,
        project.Name,
        project.WorkspacePath,
        project.Model,
        project.Instructions,
        project.ContextFiles,
        project.CreatedAt,
        hasAgentsMd = MinuAI.Tools.Projects.ProjectStore.ReadAgentsMd(project.WorkspacePath).Length > 0,
        contextLength = _rt.Projects.ReadContext(project.Id).Length
    };

    private async Task<IResult> SaveProject(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var id = body.Str("id");
        var name = body.Str("name").Trim();
        if (name.Length == 0)
            return Results.Json(new { error = "project_name_required" }, statusCode: 400);
        var workspace = body.Str("workspacePath").Trim();
        if (workspace.Length > 0 && !Directory.Exists(workspace))
            return Results.Json(new { error = "workspace_missing" }, statusCode: 400);
        var contextFiles = body["contextFiles"] is JsonArray files
            ? files.Select(f => f?.ToString() ?? "").Where(f => f.Length > 0).ToList()
            : null;
        if (id.Length == 0)
        {
            var created = _rt.Projects.Create(name, workspace, body.Str("model"),
                body.Str("instructions"));
            if (contextFiles is not null)
                _rt.Projects.Update(created.Id, contextFiles: contextFiles);
            return Results.Json(new { project = ProjectView(_rt.Projects.Get(created.Id)!) });
        }
        if (!_rt.Projects.Update(id, name, workspace, body.Str("model"),
                body.Str("instructions"), contextFiles))
            return Results.Json(new { error = "project_not_found" }, statusCode: 404);
        return Results.Json(new { project = ProjectView(_rt.Projects.Get(id)!) });
    }

    private IResult DeleteProject(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        return Results.Json(new { ok = _rt.Projects.Delete(id) });
    }

    private IResult ProjectContext(HttpContext ctx, string id)
    {
        if (!Guard(ctx, false)) return Deny();
        if (_rt.Projects.Get(id) is null)
            return Results.Json(new { error = "project_not_found" }, statusCode: 404);
        return Results.Json(new { text = _rt.Projects.ReadContext(id) });
    }

    private async Task<IResult> SaveProjectContext(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        if (_rt.Projects.Get(id) is null)
            return Results.Json(new { error = "project_not_found" }, statusCode: 404);
        var body = await Body(ctx);
        _rt.Projects.WriteContext(id, body.Str("text"));
        return Results.Json(new { ok = true });
    }

    private IResult ProjectAgents(HttpContext ctx, string id)
    {
        if (!Guard(ctx, false)) return Deny();
        var project = _rt.Projects.Get(id);
        if (project is null)
            return Results.Json(new { error = "project_not_found" }, statusCode: 404);
        var text = MinuAI.Tools.Projects.ProjectStore.ReadAgentsMd(project.WorkspacePath);
        return Results.Json(new { found = text.Length > 0, text });
    }

    // ---------- memory ----------

    private IResult MemoryEntries(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        return Results.Json(new { entries = _rt.Memory.All() });
    }

    private async Task<IResult> AddMemory(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var text = body.Str("text").Trim();
        if (text.Length == 0)
            return Results.Json(new { error = "memory_text_required" }, statusCode: 400);
        return Results.Json(new { entry = _rt.Memory.Add(text, body.Str("projectId")) });
    }

    private async Task<IResult> UpdateMemory(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        return Results.Json(new { ok = _rt.Memory.Update(id, body.Str("text")) });
    }

    private IResult DeleteMemory(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        return Results.Json(new { ok = _rt.Memory.Delete(id) });
    }

    // ---------- skills ----------

    private IResult Skills(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        var items = _rt.Skills.All().Select(s => new
        {
            s.Id,
            s.Name,
            s.Description,
            s.Enabled,
            s.CreatedAt,
            resources = _rt.Skills.Resources(s.Id)
        }).ToArray();
        return Results.Json(new { skills = items });
    }

    private async Task<IResult> CreateSkill(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var name = body.Str("name").Trim();
        if (name.Length == 0)
            return Results.Json(new { error = "skill_name_required" }, statusCode: 400);
        var skill = _rt.Skills.Create(name, body.Str("description"), body.Str("instructions"));
        return Results.Json(new { skill });
    }

    private IResult SkillDetail(HttpContext ctx, string id)
    {
        if (!Guard(ctx, false)) return Deny();
        var skill = _rt.Skills.Get(id);
        if (skill is null) return Results.Json(new { error = "skill_not_found" }, statusCode: 404);
        return Results.Json(new
        {
            skill,
            instructions = _rt.Skills.ReadInstructions(id),
            resources = _rt.Skills.Resources(id)
        });
    }

    private async Task<IResult> UpdateSkill(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var ok = _rt.Skills.Update(id,
            body.ContainsKey("name") ? body.Str("name") : null,
            body.ContainsKey("description") ? body.Str("description") : null,
            body.ContainsKey("instructions") ? body.Str("instructions") : null,
            body.ContainsKey("enabled") ? body.Bool("enabled") : null);
        return Results.Json(new { ok });
    }

    private IResult DeleteSkill(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        return Results.Json(new { ok = _rt.Skills.Delete(id) });
    }

    // ---------- templates ----------

    private IResult Templates(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        return Results.Json(new { templates = _rt.Templates.All() });
    }

    private async Task<IResult> CreateTemplate(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var source = body.Str("sourcePath").Trim();
        if (!File.Exists(source))
            return Results.Json(new { error = "source_missing" }, statusCode: 400);
        try
        {
            return Results.Json(new { template = _rt.Templates.Create(body.Str("name"), source) });
        }
        catch (Exception ex)
        {
            return Results.Json(new { error = ex.Message }, statusCode: 400);
        }
    }

    private IResult DeleteTemplate(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        return Results.Json(new { ok = _rt.Templates.Delete(id) });
    }

    private async Task<IResult> UseTemplate(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        try
        {
            var path = _rt.Templates.Materialize(id, Path.Combine(_rt.Store.DataDir, "documents"),
                body.Str("name"));
            return Results.Json(new { ok = true, path = Relative(path) });
        }
        catch (Exception ex)
        {
            return Results.Json(new { error = ex.Message }, statusCode: 400);
        }
    }

    // ---------- schedules ----------

    private IResult Schedules(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        return Results.Json(new
        {
            running = _rt.ScheduleRunner.Running,
            schedules = _rt.Schedules.All()
        });
    }

    private async Task<IResult> CreateSchedule(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var prompt = body.Str("prompt").Trim();
        if (prompt.Length == 0)
            return Results.Json(new { error = "prompt_required" }, statusCode: 400);
        var schedule = _rt.Schedules.Create(body.Str("title"), prompt, body.Str("model"),
            body.Int("intervalMinutes", 60), body.Str("projectId"));
        return Results.Json(new { schedule });
    }

    private async Task<IResult> UpdateSchedule(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var ok = _rt.Schedules.Update(id,
            body.ContainsKey("title") ? body.Str("title") : null,
            body.ContainsKey("prompt") ? body.Str("prompt") : null,
            body.ContainsKey("model") ? body.Str("model") : null,
            body.ContainsKey("intervalMinutes") ? body.Int("intervalMinutes", 60) : null,
            body.ContainsKey("enabled") ? body.Bool("enabled") : null);
        return Results.Json(new { ok });
    }

    private IResult DeleteSchedule(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        return Results.Json(new { ok = _rt.Schedules.Delete(id) });
    }

    private async Task<IResult> RunSchedule(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        try
        {
            var (ok, report) = await _rt.ScheduleRunner.RunNowAsync(id, ctx.RequestAborted);
            return Results.Json(new { ok, report });
        }
        catch (InvalidOperationException ex)
        {
            return Results.Json(new { error = ex.Message }, statusCode: 404);
        }
    }

    // ---------- goals ----------

    private IResult Goals(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        return Results.Json(new { goals = _rt.Goals.All() });
    }

    private async Task<IResult> CreateGoal(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var prompt = body.Str("prompt").Trim();
        if (prompt.Length == 0)
            return Results.Json(new { error = "goal_required" }, statusCode: 400);
        var goal = _rt.Goals.Create(body.Str("title"), prompt, body.Str("model"),
            body.Str("projectId"), body.Str("workspace"),
            body.Int("budgetTokens", 20000), body.Int("budgetSeconds", 600));
        return Results.Json(new { goal });
    }

    private IResult GoalDetail(HttpContext ctx, string id)
    {
        if (!Guard(ctx, false)) return Deny();
        var goal = _rt.Goals.Get(id);
        return goal is null
            ? Results.Json(new { error = "goal_not_found" }, statusCode: 404)
            : Results.Json(new { goal });
    }

    private async Task<IResult> RunGoal(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        var goal = _rt.Goals.Get(id);
        if (goal is null) return Results.Json(new { error = "goal_not_found" }, statusCode: 404);
        if (string.IsNullOrWhiteSpace(goal.Model))
            return Results.Json(new { error = "model_required" }, statusCode: 400);
        if (!Workspace.TryOpen(goal.Workspace, out var workspace, out var error))
            return Results.Json(new { error }, statusCode: 400);

        var tools = new WorkspaceTools(workspace,
            Path.Combine(_rt.Store.DataDir, "tools-actions.log"))
        {
            AllowShell = _rt.State.Settings.AllowShellInGoals,
            Checkpoints = _rt.Checkpoints,
            PreHook = _rt.State.Settings.PreToolHook,
            PostHook = _rt.State.Settings.PostToolHook,
            RunId = goal.Id,
            TaskId = "goal"
        };
        IToolRunner runner = tools;
        if (_rt.State.Settings.FileAccessLevel == "readonly") runner = new ReadOnlyTools(tools);

        var system = _rt.Projects.PromptFor(goal.ProjectId) + _rt.Memory.PromptFor(goal.ProjectId) +
                     "\n" + CoworkSystemPrompt();
        var cts = new CancellationTokenSource();
        _goalRuns[id] = cts;
        _ = Task.Run(async () =>
        {
            try
            {
                await _rt.GoalRunner.RunAsync(goal, new RouterChatModel(_rt.Router), runner,
                    system, cts.Token);
            }
            finally
            {
                _goalRuns.TryRemove(id, out _);
                cts.Dispose();
            }
        }, CancellationToken.None);
        return Results.Json(new { ok = true, status = "active" });
    }

    private IResult StopGoal(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        if (_goalRuns.TryGetValue(id, out var cts))
        {
            cts.Cancel();
            return Results.Json(new { ok = true });
        }
        return Results.Json(new { ok = false, error = "goal_not_running" }, statusCode: 409);
    }

    private IResult DeleteGoal(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        if (_goalRuns.ContainsKey(id))
            return Results.Json(new { error = "goal_is_running" }, statusCode: 409);
        return Results.Json(new { ok = _rt.Goals.Delete(id) });
    }

    private static string CoworkSystemPrompt() =>
        """
        You are MinuAI, a careful desktop agent. Work only inside the workspace.
        Use tools by replying with a single JSON object: {"tool":"fs.list","args":{"path":"."}}
        Available tools: fs.list, fs.read, fs.write.
        When you are done, reply with {"final":true,"summary":"...","acceptance":"..."}.
        """;

    // ---------- plan / subagents ----------

    /// <summary>System-prompt block that teaches the chat model the tool protocol.</summary>
    private static string ChatToolPrompt(IReadOnlyList<string> tools, string root, bool readonlyMode)
    {
        var lines = new StringBuilder();
        lines.AppendLine("TOOLS ARE ENABLED for this conversation.");
        if (root.Length > 0)
            lines.AppendLine("Workspace root (all paths are relative to it): " + root);
        else
            lines.AppendLine("No workspace folder is attached; file tools are unavailable.");
        lines.AppendLine("Available tools: " + string.Join(", ", tools) + ".");
        lines.AppendLine("To call a tool, reply with ONLY one JSON object and nothing else:");
        if (tools.Contains("fs.list"))
            lines.AppendLine("""{"tool":"fs.list","args":{"path":".","depth":3}}""");
        if (tools.Contains("fs.read"))
            lines.AppendLine("""{"tool":"fs.read","args":{"path":"src/app.js"}}""");
        if (!readonlyMode)
        {
            if (tools.Contains("fs.write"))
                lines.AppendLine("""{"tool":"fs.write","args":{"path":"notes.md","content":"..."}}""");
            if (tools.Contains("shell.run"))
                lines.AppendLine("""{"tool":"shell.run","args":{"command":"dir"}}""");
        }
        if (tools.Any(tool => tool.StartsWith("mcp.", StringComparison.OrdinalIgnoreCase)))
            lines.AppendLine("Tools named mcp.<server>.<tool> call a remote MCP server; " +
                             "put that server tool's own arguments object in args.");
        lines.AppendLine("After each call you receive a TOOL_RESULT message; then continue.");
        lines.AppendLine("Never invent file contents you did not read. Never write outside the workspace.");
        lines.AppendLine("When the task is finished, answer normally in plain text (no JSON).");
        if (readonlyMode)
            lines.AppendLine("READ-ONLY MODE: you may only list and read files.");
        return lines.ToString().TrimEnd();
    }

    private async Task<IResult> Plan(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        if (!Workspace.TryOpen(body.Str("workspace"), out var workspace, out var error))
            return Results.Json(new { error }, statusCode: 400);
        var model = body.Str("model");
        if (model.Length == 0)
            return Results.Json(new { error = "model_required" }, statusCode: 400);
        var tools = new WorkspaceTools(workspace,
            Path.Combine(_rt.Store.DataDir, "plan-actions.log"))
        {
            PreHook = _rt.State.Settings.PreToolHook,
            PostHook = _rt.State.Settings.PostToolHook
        };
        var outcome = await _rt.Planner.PlanAsync(model, workspace.Root, tools,
            body.Str("goal"), ctx.RequestAborted);
        return Results.Json(new
        {
            ok = outcome.Ok,
            plan = outcome.Summary,
            error = outcome.Error,
            steps = outcome.Steps.Select(s => new { s.Tool, s.Ok, s.Ms })
        });
    }

    private async Task<IResult> RunSubagents(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        if (!Workspace.TryOpen(body.Str("workspace"), out var workspace, out var error))
            return Results.Json(new { error }, statusCode: 400);
        var model = body.Str("model");
        if (model.Length == 0)
            return Results.Json(new { error = "model_required" }, statusCode: 400);
        if (body["tasks"] is not JsonArray tasks || tasks.Count == 0)
            return Results.Json(new { error = "tasks_required" }, statusCode: 400);

        var requests = tasks.OfType<JsonObject>()
            .Select(t => new SubagentRequest(t.Str("name", "agent"), t.Str("task"), model))
            .ToList();
        var runner = new SubagentRunner(new RouterChatModel(_rt.Router),
            _ => new WorkspaceTools(workspace,
                Path.Combine(_rt.Store.DataDir, "subagent-actions.log"))
            {
                PreHook = _rt.State.Settings.PreToolHook,
                PostHook = _rt.State.Settings.PostToolHook
            },
            body.Int("maxParallel", 3));
        var results = await runner.RunAsync(CoworkSystemPrompt(), requests, ctx.RequestAborted);
        return Results.Json(new { results });
    }

    // ---------- web search / images ----------

    private async Task<IResult> WebSearch(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        var query = ctx.Request.Query["q"].ToString();
        var count = int.TryParse(ctx.Request.Query["count"], out var parsed) ? parsed : 8;
        var (ok, results, error) = await _rt.WebSearch.SearchAsync(query, count, ctx.RequestAborted);
        return Results.Json(new { ok, error, results });
    }

    private async Task<IResult> SaveWebSearch(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        lock (_rt.Gate)
        {
            var provider = body.Str("provider");
            _rt.State.Settings.WebSearchProvider =
                provider is "brave" or "tavily" ? provider : "";
            if (body.ContainsKey("key"))
                _rt.State.Settings.WebSearchKey = Vault.Protect(body.Str("key"));
            _rt.WebSearch.Provider = _rt.State.Settings.WebSearchProvider;
            _rt.WebSearch.ApiKey = Vault.Unprotect(_rt.State.Settings.WebSearchKey);
            _rt.Save();
        }
        return Results.Json(new { ok = true, configured = _rt.WebSearch.Configured });
    }

    private async Task<IResult> GenerateImage(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        string baseUrl = "";
        string apiKey = "";
        var model = body.Str("model", _rt.State.Settings.ImageModel);
        lock (_rt.Gate)
        {
            var providerId = body.Str("providerId", _rt.State.Settings.ImageProviderId);
            var provider = _rt.State.Provider(providerId);
            if (provider is not null)
            {
                baseUrl = provider.BaseUrl;
                var account = _rt.State.UsableAccounts(provider).FirstOrDefault();
                if (account is not null) apiKey = Vault.Unprotect(account.Secret);
            }
        }
        var result = await _rt.Images.GenerateAsync(baseUrl, apiKey, model,
            body.Str("prompt"), body.Str("size", "1024x1024"), ctx.RequestAborted);
        return Results.Json(new
        {
            result.Ok,
            result.Error,
            result.Model,
            path = result.Ok ? Relative(result.Path) : ""
        });
    }

    // ---------- mcp ----------

    private IResult McpServers(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        var servers = _rt.Mcp.All().Select(server => new
        {
            server.Id,
            server.Name,
            server.Transport,
            server.Command,
            server.Arguments,
            server.WorkingDirectory,
            server.Url,
            server.Enabled,
            server.UseOAuth,
            authorized = server.AccessToken.Length > 0
        });
        return Results.Json(new { servers });
    }

    private async Task<IResult> CreateMcpServer(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var transport = body.Str("transport").Trim().ToLowerInvariant();
        if (transport.Length == 0) transport = "stdio";
        var url = body.Str("url").Trim();
        var command = body.Str("command").Trim();
        if (transport == "http" && url.Length == 0)
            return Results.Json(new { error = "mcp_url_required" }, statusCode: 400);
        if (transport != "http" && command.Length == 0)
            return Results.Json(new { error = "mcp_command_required" }, statusCode: 400);
        var server = _rt.Mcp.Create(body.Str("name"), command, body.Str("arguments"),
            body.Str("workingDirectory"), body.Bool("enabled"), transport, url);
        return Results.Json(new { server });
    }

    private IResult DeleteMcpServer(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        return Results.Json(new { ok = _rt.Mcp.Delete(id) });
    }

    private async Task<IResult> RefreshMcpTools(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        try
        {
            await _rt.McpTools.RefreshAsync(ctx.RequestAborted);
            return Results.Json(new { ok = true, tools = _rt.McpTools.Names });
        }
        catch (Exception ex)
        {
            return Results.Json(new { ok = false, error = ex.Message }, statusCode: 400);
        }
    }

    private async Task<IResult> TestMcpServer(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        var config = _rt.Mcp.Get(id);
        if (config is null) return Results.Json(new { error = "mcp_not_found" }, statusCode: 404);
        try
        {
            await using IMcpConnection client = config.Transport == "http"
                ? await McpHttpClient.StartAsync(config, ctx.RequestAborted)
                : await McpClient.StartAsync(config, ctx.RequestAborted);
            var tools = await client.ListToolsAsync(ctx.RequestAborted);
            var resources = await client.ListResourcesAsync(ctx.RequestAborted);
            var templates = await client.ListResourceTemplatesAsync(ctx.RequestAborted);
            return Results.Json(new
            {
                ok = true,
                tools = tools.Select(t => t?["name"]?.ToString()).ToArray(),
                resources = resources.Count,
                templates = templates.Count
            });
        }
        catch (Exception ex)
        {
            return Results.Json(new { ok = false, error = ex.Message }, statusCode: 400);
        }
    }

    // ---------- connectors ----------

    private IResult Connectors(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        return Results.Json(new { connectors = _rt.Connectors.All() });
    }

    private async Task<IResult> CreateConnector(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var url = body.Str("baseUrl").Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != "http" && uri.Scheme != "https"))
            return Results.Json(new { error = "connector_url_invalid" }, statusCode: 400);
        var connector = _rt.Connectors.Create(body.Str("name"), url, body.Str("method", "GET"),
            body.Str("headersJson", "{}"));
        return Results.Json(new { connector });
    }

    private IResult DeleteConnector(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        return Results.Json(new { ok = _rt.Connectors.Delete(id) });
    }

    private async Task<IResult> CallConnector(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var (ok, status, text, error) = await _rt.Connectors.CallAsync(id,
            body.Str("body", "{}"), ctx.RequestAborted);
        return Results.Json(new { ok, status, body = text, error });
    }

    // ---------- browser ----------

    private string BrowserEndpoint =>
        "http://127.0.0.1:" + Math.Clamp(_rt.State.Settings.BrowserPort, 1024, 65535);

    private async Task<IResult> BrowserTabs(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        var (ok, browser, error) = await Cdp.StatusAsync(BrowserEndpoint, ctx.RequestAborted);
        if (!ok) return Results.Json(new { ok = false, error = "browser_not_running", detail = error });
        var tabs = await Cdp.TabsAsync(BrowserEndpoint, ctx.RequestAborted);
        return Results.Json(new { ok = true, browser, tabs });
    }

    private IResult BrowserDetect(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        var settings = _rt.State.Settings;
        var installed = BrowserLauncher.Detect();
        return Results.Json(new
        {
            ok = true,
            selected = settings.BrowserKind,
            customPath = settings.BrowserPath,
            port = Math.Clamp(settings.BrowserPort, 1024, 65535),
            browsers = installed
        });
    }

    private async Task<IResult> BrowserStatus(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        var (ok, browser, detail) = await Cdp.StatusAsync(BrowserEndpoint, ctx.RequestAborted);
        return Results.Json(new
        {
            ok,
            running = ok,
            browser,
            port = Math.Clamp(_rt.State.Settings.BrowserPort, 1024, 65535),
            error = ok ? null : "browser_not_running",
            detail = ok ? null : detail
        });
    }

    private async Task<IResult> LaunchBrowser(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var settings = _rt.State.Settings;
        var port = Math.Clamp(settings.BrowserPort, 1024, 65535);
        var profile = Path.Combine(_rt.Store.DataDir, "chrome-profile");
        var kind = body.Str("browser");
        if (kind.Length == 0) kind = settings.BrowserKind;
        var customPath = body.Str("path");
        if (customPath.Length == 0) customPath = settings.BrowserPath;
        var process = BrowserLauncher.Launch(port, profile, kind, customPath, body.Bool("headless"), out var launchError);
        if (process is null)
            return Results.Json(new { ok = false, error = launchError ?? "browser_not_found" }, statusCode: 400);
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var (ok, _) = await Cdp.ProbeAsync(BrowserEndpoint, ctx.RequestAborted);
            if (ok)
            {
                var (_, browser, _) = await Cdp.StatusAsync(BrowserEndpoint, ctx.RequestAborted);
                return Results.Json(new { ok = true, port, browser });
            }
            await Task.Delay(400, ctx.RequestAborted);
        }
        return Results.Json(new { ok = false, error = "browser_start_timeout" }, statusCode: 400);
    }

    private async Task<IResult> BrowserAction(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var action = body.Str("action");
        var tabId = body.Str("tabId");

        if (action == "new_tab")
        {
            var created = await Cdp.NewTabAsync(BrowserEndpoint, body.Str("url"), ctx.RequestAborted);
            return created is null
                ? Results.Json(new { ok = false, error = "browser_new_tab_failed" }, statusCode: 400)
                : Results.Json(new { ok = true, action, tab = created });
        }
        if (action == "activate_tab")
        {
            var ok = await Cdp.ActivateTabAsync(BrowserEndpoint, tabId, ctx.RequestAborted);
            return Results.Json(new { ok, action, tabId }, statusCode: ok ? 200 : 400);
        }
        if (action == "close_tab")
        {
            var ok = await Cdp.CloseTabAsync(BrowserEndpoint, tabId, ctx.RequestAborted);
            return Results.Json(new { ok, action, tabId }, statusCode: ok ? 200 : 400);
        }

        var tabs = await Cdp.TabsAsync(BrowserEndpoint, ctx.RequestAborted);
        if (tabs.Count == 0)
            return Results.Json(new { ok = false, error = "browser_no_tabs" }, statusCode: 400);
        var tab = tabs.FirstOrDefault(t => t.Id == tabId) ?? tabs[0];
        await using var session = await CdpSession.ConnectAsync(tab.WebSocketUrl, ctx.RequestAborted);
        switch (action)
        {
            case "navigate":
                await session.NavigateAsync(body.Str("url"), ctx.RequestAborted);
                return Results.Json(new { ok = true, action });
            case "text":
                var text = await session.EvaluateAsync(
                    "document.body ? document.body.innerText.slice(0,20000) : ''", ctx.RequestAborted);
                return Results.Json(new { ok = true, action, text });
            case "evaluate":
                var value = await session.EvaluateAsync(body.Str("expression"), ctx.RequestAborted);
                return Results.Json(new { ok = true, action, value });
            case "click":
                await session.ClickAsync(body.Str("selector"), ctx.RequestAborted);
                return Results.Json(new { ok = true, action });
            case "type":
                await session.TypeAsync(body.Str("selector"), body.Str("text"), ctx.RequestAborted);
                return Results.Json(new { ok = true, action });
            case "screenshot":
                var fullPage = body.Bool("fullPage");
                var format = string.Equals(body.Str("format"), "jpeg", StringComparison.OrdinalIgnoreCase)
                    ? "jpeg" : "png";
                var bytes = await session.ScreenshotAsync(ctx.RequestAborted, fullPage, format);
                return Results.Bytes(bytes, format == "jpeg" ? "image/jpeg" : "image/png");
            default:
                return Results.Json(new { error = "unknown_action" }, statusCode: 400);
        }
    }

    // ---------- voice ----------

    private IResult VoiceInfo(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        var cultures = SapiVoice.RecognizerCultures();
        return Results.Json(new
        {
            available = SapiVoice.Available(),
            voices = SapiVoice.Voices(),
            recognizers = SapiVoice.Recognizers(),
            recognizerCultures = cultures,
            persianRecognizer = SapiVoice.PersianRecognizerInstalled(),
            sttSupported = cultures.Count > 0,
            note = cultures.Count > 0 ? "" : "no_recognizer"
        });
    }

    private async Task<IResult> VoiceListen(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var culture = body.Str("culture");
        var seconds = body.Int("seconds", 15);
        var result = await Task.Run(
            () => SapiVoice.RecognizeMicrophone(culture, seconds), ctx.RequestAborted);
        return Results.Json(new
        {
            result.Ok,
            result.Text,
            result.Confidence,
            result.Recognizer,
            result.Error
        });
    }

    private async Task<IResult> VoiceRecognize(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var path = body.Str("path");
        if (path.Length == 0) return Results.Json(new { ok = false, error = "path_required" }, statusCode: 400);
        var full = Path.IsPathRooted(path) ? path : Path.Combine(_rt.Store.DataDir, path);
        var culture = body.Str("culture");
        var seconds = body.Int("seconds", 60);
        var result = await Task.Run(
            () => SapiVoice.RecognizeFile(full, culture, seconds), ctx.RequestAborted);
        return Results.Json(new
        {
            result.Ok,
            result.Text,
            result.Confidence,
            result.Recognizer,
            result.Error
        });
    }

    private async Task<IResult> VoiceSpeak(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        try
        {
            SapiVoice.Speak(body.Str("text"));
            return Results.Json(new { ok = true });
        }
        catch (Exception ex)
        {
            return Results.Json(new { ok = false, error = ex.Message }, statusCode: 400);
        }
    }

    private async Task<IResult> VoiceWav(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var dir = Path.Combine(_rt.Store.DataDir, "audio");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "speech-" + DateTimeOffset.Now.ToString("yyyyMMdd-HHmmss",
            System.Globalization.CultureInfo.InvariantCulture) + ".wav");
        try
        {
            SapiVoice.SpeakToWav(body.Str("text"), path);
            return Results.Json(new { ok = true, path = Relative(path), bytes = new FileInfo(path).Length });
        }
        catch (Exception ex)
        {
            return Results.Json(new { ok = false, error = ex.Message }, statusCode: 400);
        }
    }
}
