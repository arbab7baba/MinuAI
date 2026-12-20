using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using MinuAI.Agent;
using MinuAI.Computer;
using MinuAI.Core;
using MinuAI.Core.Chat;
using MinuAI.Core.Gateway;
using MinuAI.Core.Licensing;
using MinuAI.Core.Providers;
using MinuAI.Core.Security;
using MinuAI.Ui;

namespace MinuAI.Desktop;

/// <summary>The loopback-only HTTP surface used by the dashboard and the gateway.</summary>
public sealed partial class AdminApi
{
    private static readonly HttpClient Probe = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    })
    { Timeout = TimeSpan.FromSeconds(20) };

    private readonly AppRuntime _rt;
    private readonly AdminSession _session;
    private readonly Func<Task> _shutdown;
    private DateTimeOffset _nextLoginAttempt = DateTimeOffset.MinValue;

    public AdminApi(AppRuntime rt, AdminSession session, Func<Task> shutdown)
    {
        _rt = rt;
        _session = session;
        _shutdown = shutdown;
    }

    public void Map(WebApplication app)
    {
        // The commercial build refuses every data endpoint until a valid license
        // is in place. Static UI, health, login and the license endpoints stay open
        // so the user can actually reach the activation screen.
        app.Use(async (ctx, next) =>
        {
            if (LicenseExempt(ctx.Request.Path) || _rt.License.AllowsUse)
            {
                await next();
                return;
            }
            ctx.Response.StatusCode = StatusCodes.Status402PaymentRequired;
            await ctx.Response.WriteAsJsonAsync(new { error = "license_required" });
        });

        app.MapGet("/health", (Delegate)Health);
        app.MapGet("/", (Delegate)Index);
        app.MapGet("/assets/{**path}", (Delegate)Asset);
        app.MapGet("/{file}", (Delegate)RootFile);

        app.MapGet("/admin/api/session", (Delegate)Session);
        app.MapPost("/admin/api/login", (Delegate)Login);
        app.MapPost("/admin/api/logout", (Delegate)Logout);
        app.MapGet("/admin/api/overview", (Delegate)Overview);
        app.MapGet("/admin/api/state", (Delegate)State);
        app.MapGet("/admin/api/presets", (Delegate)Presets);
        app.MapPost("/admin/api/settings", (Delegate)SaveSettings);

        app.MapPost("/admin/api/providers", (Delegate)SaveProvider);
        app.MapDelete("/admin/api/providers/{id}", (Delegate)DeleteProvider);
        app.MapPost("/admin/api/providers/{id}/accounts", (Delegate)SaveAccount);
        app.MapDelete("/admin/api/providers/{id}/accounts/{accountId}", (Delegate)DeleteAccount);
        app.MapPost("/admin/api/providers/{id}/test", (Delegate)TestProvider);
        app.MapGet("/admin/api/providers/{id}/models", (Delegate)FetchProviderModels);

        app.MapPost("/admin/api/models", (Delegate)SaveModel);
        app.MapPost("/admin/api/models/bulk", (Delegate)SaveModelsBulk);
        app.MapDelete("/admin/api/models", (Delegate)DeleteModel);

        app.MapGet("/admin/api/keys", (Delegate)Keys);
        app.MapPost("/admin/api/keys", (Delegate)CreateKey);
        app.MapGet("/admin/api/keys/{id}/secret", (Delegate)KeySecret);
        app.MapPost("/admin/api/keys/{id}/revoke", (Delegate)RevokeKey);
        app.MapDelete("/admin/api/keys/{id}", (Delegate)DeleteKey);

        app.MapPost("/admin/api/shutdown", (Delegate)Shutdown);

        app.MapGet("/admin/api/license", (Delegate)LicenseStatus);
        app.MapPost("/admin/api/license", (Delegate)ActivateLicense);
        app.MapPost("/admin/api/license/online", (Delegate)ActivateLicenseOnline);
        app.MapPost("/admin/api/license/revalidate", (Delegate)RevalidateLicense);
        app.MapDelete("/admin/api/license", (Delegate)ClearLicense);
        app.MapPost("/admin/api/eula", (Delegate)AcceptEula);

        app.MapGet("/admin/api/chat/conversations", (Delegate)ChatConversations);
        app.MapPost("/admin/api/chat/conversations", (Delegate)CreateConversation);
        app.MapPost("/admin/api/chat/conversations/{id}", (Delegate)UpdateConversation);
        app.MapDelete("/admin/api/chat/conversations/{id}", (Delegate)DeleteConversation);
        app.MapGet("/admin/api/chat/conversations/{id}/messages", (Delegate)ConversationMessages);
        app.MapPatch("/admin/api/chat/conversations/{id}/messages/{messageId}", (Delegate)UpdateChatMessage);
        app.MapDelete("/admin/api/chat/conversations/{id}/messages/{messageId}", (Delegate)DeleteChatMessage);
        app.MapGet("/admin/api/chat/models", (Delegate)ChatModels);
        app.MapPost("/admin/api/chat/stream", (Delegate)ChatStream);

        app.MapGet("/admin/api/cowork/runs", (Delegate)CoworkRuns);
        app.MapPost("/admin/api/cowork/runs", (Delegate)CreateCoworkRun);
        app.MapGet("/admin/api/cowork/runs/{id}", (Delegate)CoworkRunDetail);
        app.MapPost("/admin/api/cowork/runs/{id}/kill", (Delegate)KillCoworkRun);
        app.MapDelete("/admin/api/cowork/runs/{id}", (Delegate)DeleteCoworkRun);
        app.MapGet("/admin/api/cowork/runs/{id}/events", (Delegate)CoworkEvents);

        app.MapGet("/admin/api/computer/screenshot", (Delegate)ComputerScreenshot);
        app.MapGet("/admin/api/computer/runs", (Delegate)ComputerRuns);
        app.MapPost("/admin/api/computer/runs", (Delegate)CreateComputerRun);
        app.MapGet("/admin/api/computer/runs/{id}", (Delegate)ComputerRunDetail);
        app.MapPost("/admin/api/computer/runs/{id}/kill", (Delegate)KillComputerRun);
        app.MapPost("/admin/api/computer/runs/{id}/confirm", (Delegate)ConfirmComputerAction);
        app.MapDelete("/admin/api/computer/runs/{id}", (Delegate)DeleteComputerRun);
        app.MapGet("/admin/api/computer/runs/{id}/events", (Delegate)ComputerEvents);

        app.MapPost("/v1/chat/completions", (Delegate)ChatCompletions);
        app.MapGet("/v1/models", (Delegate)Models);

        MapTools(app);
    }

    // ---------- static ui ----------

    private IResult Index(HttpContext ctx)
    {
        var html = UiAssets.ReadText("index.html");
        return html is null
            ? Results.Text("UI assets are missing from the build.", statusCode: 500)
            : Results.Content(html, "text/html; charset=utf-8");
    }

    private IResult RootFile(HttpContext ctx, string file) => Serve(file);

    private IResult Asset(HttpContext ctx, string path) => Serve("assets/" + path);

    private static IResult Serve(string relative)
    {
        using var stream = UiAssets.Open(relative);
        if (stream is null) return Results.NotFound();
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return Results.Bytes(memory.ToArray(), UiAssets.ContentType(relative));
    }

    // ---------- session ----------

    private IResult Health(HttpContext ctx)
    {
        var (providers, models) = Counts();
        return Results.Json(new
        {
            name = "MinuAI Pro",
            version = _rt.Version,
            status = "ok",
            port = _rt.ActualPort,
            providers,
            models
        });
    }

    private IResult Session(HttpContext ctx)
    {
        bool hasPassword;
        bool eula;
        lock (_rt.Gate)
        {
            hasPassword = _rt.State.Password is not null;
            eula = _rt.State.Settings.EulaAcceptedAt is not null;
        }
        return Results.Json(new
        {
            authenticated = _session.Valid(ctx),
            hasPassword,
            firstRun = !hasPassword,
            version = _rt.Version,
            port = _rt.ActualPort,
            edition = _rt.Edition,
            licenseRequired = _rt.License.Required,
            licenseValid = _rt.License.Current.Valid,
            eulaAccepted = eula
        });
    }

    private async Task<IResult> Login(HttpContext ctx)
    {
        if (ctx.Request.Headers["X-MinuAI"].ToString() != "1") return Deny();
        if (DateTimeOffset.UtcNow < _nextLoginAttempt)
            return Results.Json(new { error = "too_many_attempts" }, statusCode: 429);

        var body = await Body(ctx);
        var password = body.Str("password");
        var remember = body.Bool("remember");
        if (password.Length < 8)
            return Results.Json(new { error = "password_too_short" }, statusCode: 400);

        lock (_rt.Gate)
        {
            if (_rt.State.Password is null)
            {
                _rt.State.Password = PasswordHash.Create(password);
                _rt.Save();
            }
            else if (!PasswordHash.Verify(password, _rt.State.Password))
            {
                _nextLoginAttempt = DateTimeOffset.UtcNow.AddSeconds(2);
                return Results.Json(new { error = "invalid_password" }, statusCode: 401);
            }
        }

        var lifetime = remember ? TimeSpan.FromDays(30) : TimeSpan.FromHours(12);
        var token = _session.Create(lifetime);
        ctx.Response.Cookies.Append(AdminSession.CookieName, token, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            MaxAge = remember ? lifetime : null
        });
        return Results.Json(new { ok = true });
    }

    private IResult Logout(HttpContext ctx)
    {
        _session.Revoke(ctx);
        ctx.Response.Cookies.Delete(AdminSession.CookieName);
        return Results.Json(new { ok = true });
    }

    // ---------- dashboard data ----------

    private IResult Overview(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        var (providers, models) = Counts();
        lock (_rt.Gate)
        {
            return Results.Json(new
            {
                gatewayRunning = _rt.Gateway.Running,
                port = _rt.ActualPort,
                baseUrl = _rt.BaseUrl,
                version = _rt.Version,
                providers,
                models,
                keys = _rt.State.ClientKeys.Count(k => !k.Revoked),
                requests = _rt.State.Providers.Sum(p => p.Requests),
                failures = _rt.State.Providers.Sum(p => p.Failures)
            });
        }
    }

    private IResult State(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        lock (_rt.Gate)
        {
            return Results.Json(new
            {
                providers = _rt.State.Providers.Select(ProviderView).ToArray(),
                models = _rt.State.Models,
                keys = _rt.State.ClientKeys.Select(KeyView).ToArray(),
                settings = _rt.State.Settings
            });
        }
    }

    private IResult Presets(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        return Results.Json(new { presets = ProviderPresets.All });
    }

    private async Task<IResult> SaveSettings(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        lock (_rt.Gate)
        {
            var settings = _rt.State.Settings;
            if (body.ContainsKey("language"))
                settings.Language = body.Str("language") == "en" ? "en" : "fa";
            if (body.ContainsKey("theme"))
            {
                var theme = body.Str("theme");
                settings.Theme = theme is "light" or "dark" ? theme : "system";
            }
            if (body.ContainsKey("requireKey"))
                settings.RequireKeyForLocalhost = body.Bool("requireKey");
            if (body.ContainsKey("openBrowserOnStart"))
                settings.OpenBrowserOnStart = body.Bool("openBrowserOnStart");
            if (body.ContainsKey("startWithWindows"))
            {
                settings.StartWithWindows = body.Bool("startWithWindows");
                MinuAI.Tools.Host.HostTools.SetStartWithWindows(settings.StartWithWindows);
            }
            if (body.ContainsKey("reasoningEffort"))
            {
                var effort = body.Str("reasoningEffort");
                settings.ReasoningEffort = effort is "low" or "medium" or "high" ? effort : "";
            }
            if (body.ContainsKey("fileAccessLevel"))
                settings.FileAccessLevel = body.Str("fileAccessLevel") == "readonly"
                    ? "readonly" : "workspace";
            if (body.ContainsKey("confirmPolicy"))
                settings.ConfirmPolicy = body.Str("confirmPolicy") == "auto" ? "auto" : "manual";
            if (body.ContainsKey("allowShellInGoals"))
                settings.AllowShellInGoals = body.Bool("allowShellInGoals");
            if (body.ContainsKey("allowShellInChat"))
                settings.AllowShellInChat = body.Bool("allowShellInChat");
            if (body.ContainsKey("fallbackModels"))
                settings.FallbackModels = body.Str("fallbackModels").Trim();
            if (body.ContainsKey("preToolHook"))
                settings.PreToolHook = body.Str("preToolHook").Trim();
            if (body.ContainsKey("postToolHook"))
                settings.PostToolHook = body.Str("postToolHook").Trim();
            if (body.ContainsKey("updateFeedUrl"))
                settings.UpdateFeedUrl = body.Str("updateFeedUrl").Trim();
            if (body.ContainsKey("updatePublicKey"))
                settings.UpdatePublicKey = body.Str("updatePublicKey").Trim();
            if (body.ContainsKey("proxyUrl"))
                settings.ProxyUrl = body.Str("proxyUrl").Trim();
            if (body.ContainsKey("proxyBypassLocal"))
                settings.ProxyBypassLocal = body.Bool("proxyBypassLocal", true);
            if (body.ContainsKey("marketplaceUrl"))
                settings.MarketplaceUrl = body.Str("marketplaceUrl").Trim();
            if (body.ContainsKey("marketplacePublicKey"))
                settings.MarketplacePublicKey = body.Str("marketplacePublicKey").Trim();
            if (body.ContainsKey("imageProviderId"))
                settings.ImageProviderId = body.Str("imageProviderId");
            if (body.ContainsKey("imageModel"))
                settings.ImageModel = body.Str("imageModel");
            if (body.ContainsKey("browserPort"))
                settings.BrowserPort = Math.Clamp(body.Int("browserPort", 9222), 1024, 65535);
            if (body.ContainsKey("browserKind"))
            {
                var kind = body.Str("browserKind").Trim().ToLowerInvariant();
                settings.BrowserKind = kind is "chrome" or "edge" or "brave" or "opera" or "vivaldi"
                    or "chromium" or "firefox" or "custom" ? kind : "auto";
            }
            if (body.ContainsKey("browserPath"))
                settings.BrowserPath = body.Str("browserPath").Trim();
            if (body.ContainsKey("notifyOnFinish"))
                settings.NotifyOnFinish = body.Bool("notifyOnFinish");
            if (body.ContainsKey("defaultProjectId"))
                settings.DefaultProjectId = body.Str("defaultProjectId");
            _rt.Save();
            return Results.Json(new { ok = true, settings });
        }
    }

    // ---------- providers ----------

    private async Task<IResult> SaveProvider(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var id = body.Str("id");
        var name = body.Str("name").Trim();
        var baseUrl = body.Str("baseUrl").Trim();
        if (name.Length == 0) return Results.Json(new { error = "provider_name_required" }, statusCode: 400);
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != "http" && uri.Scheme != "https"))
            return Results.Json(new { error = "invalid_base_url" }, statusCode: 400);

        var protocol = body.Str("protocol") == "anthropic"
            ? UpstreamProtocol.Anthropic
            : UpstreamProtocol.OpenAi;

        lock (_rt.Gate)
        {
            var provider = id.Length > 0 ? _rt.State.Provider(id) : null;
            if (provider is null)
            {
                provider = new Provider { Id = id.Length > 0 ? id : Ids.New("prv") };
                _rt.State.Providers.Add(provider);
            }
            provider.Name = name;
            provider.PresetId = body.Str("presetId", "custom");
            provider.BaseUrl = baseUrl.TrimEnd('/');
            provider.Protocol = protocol;
            provider.Enabled = !body.ContainsKey("enabled") || body.Bool("enabled");
            provider.TimeoutSeconds = Math.Clamp(body.Int("timeoutSeconds", 120), 5, 600);
            provider.MaxRetries = Math.Clamp(body.Int("maxRetries", 2), 0, 5);
            _rt.Save();
            return Results.Json(new { provider = ProviderView(provider) });
        }
    }

    private IResult DeleteProvider(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        lock (_rt.Gate)
        {
            var removed = _rt.State.Providers.RemoveAll(p => p.Id == id) > 0;
            if (removed) _rt.State.Models.RemoveAll(m => m.ProviderId == id);
            _rt.Save();
            return Results.Json(new { ok = removed });
        }
    }

    private async Task<IResult> SaveAccount(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var key = body.Str("key").Trim();
        var accountId = body.Str("id");
        lock (_rt.Gate)
        {
            var provider = _rt.State.Provider(id);
            if (provider is null) return Results.Json(new { error = "not_found" }, statusCode: 404);

            var account = accountId.Length > 0
                ? provider.Accounts.FirstOrDefault(a => a.Id == accountId)
                : null;
            if (account is null)
            {
                if (key.Length == 0)
                    return Results.Json(new { error = "account_key_required" }, statusCode: 400);
                account = new Account { Id = accountId.Length > 0 ? accountId : Ids.New("acc") };
                provider.Accounts.Add(account);
            }
            account.Name = body.Str("name");
            if (key.Length > 0) account.Secret = Vault.Protect(key);
            account.Enabled = !body.ContainsKey("enabled") || body.Bool("enabled");
            account.Health = HealthState.Unknown;
            account.LastError = "";
            account.CooldownUntil = null;
            _rt.Save();
            return Results.Json(new { account = AccountView(account) });
        }
    }

    private IResult DeleteAccount(HttpContext ctx, string id, string accountId)
    {
        if (!Guard(ctx, true)) return Deny();
        lock (_rt.Gate)
        {
            var provider = _rt.State.Provider(id);
            if (provider is null) return Results.Json(new { error = "not_found" }, statusCode: 404);
            var removed = provider.Accounts.RemoveAll(a => a.Id == accountId) > 0;
            _rt.Save();
            return Results.Json(new { ok = removed });
        }
    }

    private async Task<IResult> TestProvider(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        Provider? provider;
        Account? account;
        lock (_rt.Gate)
        {
            provider = _rt.State.Provider(id);
            account = provider is null ? null : _rt.State.UsableAccounts(provider).FirstOrDefault();
        }
        if (provider is null) return Results.Json(new { error = "not_found" }, statusCode: 404);
        if (account is null) return Results.Json(new { error = "no_account" }, statusCode: 400);

        var key = Vault.Unprotect(account.Secret);
        using var request = new HttpRequestMessage(HttpMethod.Get, provider.BaseUrl.TrimEnd('/') + "/models");
        if (provider.Protocol == UpstreamProtocol.Anthropic)
        {
            request.Headers.TryAddWithoutValidation("x-api-key", key);
            request.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
        }
        else
        {
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
        }

        var started = Stopwatch.StartNew();
        try
        {
            using var response = await Probe.SendAsync(request, ctx.RequestAborted);
            var text = await response.Content.ReadAsStringAsync(ctx.RequestAborted);
            var count = CountModels(text);
            lock (_rt.Gate)
            {
                provider.Health = response.IsSuccessStatusCode ? HealthState.Ok : HealthState.Error;
                provider.LastError = response.IsSuccessStatusCode ? "" : $"HTTP {(int)response.StatusCode}";
                account.Health = provider.Health;
                account.LastError = provider.LastError;
                _rt.Save();
            }
            return Results.Json(new
            {
                ok = response.IsSuccessStatusCode,
                status = (int)response.StatusCode,
                count,
                ms = started.ElapsedMilliseconds,
                error = response.IsSuccessStatusCode ? "" : Snippet(text)
            });
        }
        catch (Exception ex)
        {
            lock (_rt.Gate)
            {
                provider.Health = HealthState.Error;
                provider.LastError = ex.Message;
                _rt.Save();
            }
            return Results.Json(new
            {
                ok = false,
                status = 0,
                count = 0,
                ms = started.ElapsedMilliseconds,
                error = ex.Message
            });
        }
    }

    // ---------- models ----------

    private async Task<IResult> FetchProviderModels(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        Provider? provider;
        Account? account;
        lock (_rt.Gate)
        {
            provider = _rt.State.Provider(id);
            account = provider is null ? null : _rt.State.UsableAccounts(provider).FirstOrDefault();
        }
        if (provider is null) return Results.Json(new { error = "not_found" }, statusCode: 404);
        if (account is null) return Results.Json(new { error = "no_account" }, statusCode: 400);

        var key = Vault.Unprotect(account.Secret);
        using var request = new HttpRequestMessage(HttpMethod.Get, provider.BaseUrl.TrimEnd('/') + "/models");
        if (provider.Protocol == UpstreamProtocol.Anthropic)
        {
            request.Headers.TryAddWithoutValidation("x-api-key", key);
            request.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
        }
        else
        {
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
        }

        var started = Stopwatch.StartNew();
        try
        {
            using var response = await Probe.SendAsync(request, ctx.RequestAborted);
            var text = await response.Content.ReadAsStringAsync(ctx.RequestAborted);
            var fetched = ParseModels(text);
            lock (_rt.Gate)
            {
                provider.Health = response.IsSuccessStatusCode ? HealthState.Ok : HealthState.Error;
                provider.LastError = response.IsSuccessStatusCode ? "" : $"HTTP {(int)response.StatusCode}";
                account.Health = provider.Health;
                account.LastError = provider.LastError;
                _rt.Save();
                var added = _rt.State.Models
                    .Where(m => m.ProviderId == provider.Id)
                    .Select(m => m.ModelId)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                var models = fetched.Select(m => new
                {
                    id = m.Id,
                    displayName = m.DisplayName,
                    ownedBy = m.OwnedBy,
                    added = added.Contains(m.Id)
                }).ToArray();
                return Results.Json(new
                {
                    ok = response.IsSuccessStatusCode,
                    status = (int)response.StatusCode,
                    count = models.Length,
                    ms = started.ElapsedMilliseconds,
                    models,
                    error = response.IsSuccessStatusCode ? "" : Snippet(text)
                });
            }
        }
        catch (Exception ex)
        {
            lock (_rt.Gate)
            {
                provider.Health = HealthState.Error;
                provider.LastError = ex.Message;
                _rt.Save();
            }
            return Results.Json(new
            {
                ok = false,
                status = 0,
                count = 0,
                ms = started.ElapsedMilliseconds,
                models = Array.Empty<object>(),
                error = ex.Message
            });
        }
    }

    private sealed record FetchedModel(string Id, string DisplayName, string OwnedBy);

    private static List<FetchedModel> ParseModels(string json)
    {
        var models = new List<FetchedModel>();
        try
        {
            if (JsonNode.Parse(json) is not JsonObject root) return models;
            var array = root["data"] as JsonArray ?? root["models"] as JsonArray;
            if (array is null) return models;
            foreach (var item in array)
            {
                if (item is not JsonObject model) continue;
                var id = model["id"]?.ToString() ?? model["name"]?.ToString() ?? "";
                if (id.Length == 0) continue;
                models.Add(new FetchedModel(
                    id,
                    model["display_name"]?.ToString() ?? model["displayName"]?.ToString() ?? "",
                    model["owned_by"]?.ToString() ?? ""));
            }
        }
        catch
        {
            // not JSON
        }
        return models;
    }

    private async Task<IResult> SaveModelsBulk(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var providerId = body.Str("providerId");
        if (body["models"] is not JsonArray items)
            return Results.Json(new { error = "models_required" }, statusCode: 400);
        lock (_rt.Gate)
        {
            if (_rt.State.Provider(providerId) is null)
                return Results.Json(new { error = "not_found" }, statusCode: 404);
            var added = 0;
            foreach (var item in items)
            {
                var modelId = item?.ToString()?.Trim() ?? "";
                if (modelId.Length == 0) continue;
                var entry = _rt.State.Models.FirstOrDefault(m =>
                    m.ProviderId == providerId &&
                    string.Equals(m.ModelId, modelId, StringComparison.OrdinalIgnoreCase));
                if (entry is null)
                {
                    _rt.State.Models.Add(new ModelEntry { ProviderId = providerId, ModelId = modelId });
                    added++;
                }
                else
                {
                    entry.Manual = true;
                }
            }
            _rt.Save();
            return Results.Json(new { ok = true, added, total = _rt.State.Models.Count });
        }
    }

    private async Task<IResult> SaveModel(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var providerId = body.Str("providerId");
        var modelId = body.Str("modelId").Trim();
        if (modelId.Length == 0) return Results.Json(new { error = "model_id_required" }, statusCode: 400);
        lock (_rt.Gate)
        {
            if (_rt.State.Provider(providerId) is null)
                return Results.Json(new { error = "not_found" }, statusCode: 404);
            var entry = _rt.State.Models.FirstOrDefault(m =>
                m.ProviderId == providerId &&
                string.Equals(m.ModelId, modelId, StringComparison.OrdinalIgnoreCase));
            if (entry is null)
            {
                entry = new ModelEntry { ProviderId = providerId, ModelId = modelId };
                _rt.State.Models.Add(entry);
            }
            entry.DisplayName = body.Str("displayName");
            entry.IsFree = body.Bool("isFree");
            entry.Manual = true;
            _rt.Save();
            return Results.Json(new { model = entry });
        }
    }

    private IResult DeleteModel(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var providerId = ctx.Request.Query["providerId"].ToString();
        var modelId = ctx.Request.Query["modelId"].ToString();
        lock (_rt.Gate)
        {
            var removed = _rt.State.Models.RemoveAll(m =>
                m.ProviderId == providerId &&
                string.Equals(m.ModelId, modelId, StringComparison.OrdinalIgnoreCase)) > 0;
            _rt.Save();
            return Results.Json(new { ok = removed });
        }
    }

    // ---------- keys ----------

    private IResult Keys(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        lock (_rt.Gate)
            return Results.Json(new { keys = _rt.State.ClientKeys.Select(KeyView).ToArray() });
    }

    private async Task<IResult> CreateKey(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var plaintext = ClientKeyAuth.Generate();
        var record = new ClientKey
        {
            Name = body.Str("name", "New key"),
            Scope = body.Str("scope") == "free" ? "free" : "all",
            Sealed = Vault.Protect(plaintext),
            Hash = ClientKeyAuth.Hash(plaintext),
            Prefix = ClientKeyAuth.PrefixOf(plaintext)
        };
        lock (_rt.Gate)
        {
            _rt.State.ClientKeys.Add(record);
            _rt.Save();
        }
        return Results.Json(new { key = KeyView(record), secret = plaintext });
    }

    private IResult KeySecret(HttpContext ctx, string id)
    {
        if (!Guard(ctx, false)) return Deny();
        lock (_rt.Gate)
        {
            var record = _rt.State.ClientKeys.FirstOrDefault(k => k.Id == id);
            if (record is null) return Results.Json(new { error = "not_found" }, statusCode: 404);
            var secret = Vault.Unprotect(record.Sealed);
            return secret.Length == 0
                ? Results.Json(new { error = "key_unavailable" }, statusCode: 409)
                : Results.Json(new { secret });
        }
    }

    private IResult RevokeKey(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        lock (_rt.Gate)
        {
            var record = _rt.State.ClientKeys.FirstOrDefault(k => k.Id == id);
            if (record is null) return Results.Json(new { error = "not_found" }, statusCode: 404);
            record.Revoked = true;
            _rt.Save();
            return Results.Json(new { ok = true });
        }
    }

    private IResult DeleteKey(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        lock (_rt.Gate)
        {
            var removed = _rt.State.ClientKeys.RemoveAll(k => k.Id == id) > 0;
            _rt.Save();
            return Results.Json(new { ok = removed });
        }
    }

    private async Task<IResult> Shutdown(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        await _shutdown();
        return Results.Json(new { ok = true });
    }

    // ---------- gateway ----------

    private IResult ChatConversations(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        return Results.Json(new { conversations = _rt.Chats.Conversations() });
    }

    private async Task<IResult> CreateConversation(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        return Results.Json(new { conversation = _rt.Chats.Create(body.Str("title"), body.Str("model")) });
    }

    private async Task<IResult> UpdateConversation(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var title = body.ContainsKey("title") ? body.Str("title") : null;
        var model = body.ContainsKey("model") ? body.Str("model") : null;
        if (!_rt.Chats.Update(id, title, model))
            return Results.Json(new { error = "conversation_not_found" }, statusCode: 404);
        return Results.Json(new { conversation = _rt.Chats.Conversation(id) });
    }

    private IResult DeleteConversation(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        return Results.Json(new { ok = _rt.Chats.Delete(id) });
    }

    private IResult ConversationMessages(HttpContext ctx, string id)
    {
        if (!Guard(ctx, false)) return Deny();
        var conversation = _rt.Chats.Conversation(id);
        if (conversation is null)
            return Results.Json(new { error = "conversation_not_found" }, statusCode: 404);
        return Results.Json(new { conversation, messages = _rt.Chats.Messages(id) });
    }

    private IResult DeleteChatMessage(HttpContext ctx, string id, string messageId)
    {
        if (!Guard(ctx, true)) return Deny();
        var removed = _rt.Chats.DeleteMessage(id, messageId);
        return removed
            ? Results.Json(new { ok = true })
            : Results.Json(new { error = "message_not_found" }, statusCode: 404);
    }

    private async Task<IResult> UpdateChatMessage(HttpContext ctx, string id, string messageId)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var content = body.Str("content");
        if (string.IsNullOrWhiteSpace(content))
            return Results.Json(new { error = "content_required" }, statusCode: 400);
        var updated = _rt.Chats.UpdateMessage(id, messageId, content);
        return updated
            ? Results.Json(new { ok = true })
            : Results.Json(new { error = "message_not_found" }, statusCode: 404);
    }

    private IResult ChatModels(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        lock (_rt.Gate)
        {
            var models = ModelResolver.Catalog(_rt.State)
                .Select(m => new
                {
                    id = m.ModelId,
                    display = m.DisplayName,
                    providerId = m.ProviderId,
                    free = m.IsFree
                })
                .ToArray();
            return Results.Json(new { models });
        }
    }

    private async Task ChatStream(HttpContext ctx)
    {
        if (!Guard(ctx, true))
        {
            ctx.Response.StatusCode = 401;
            await ctx.Response.WriteAsJsonAsync(new { error = "unauthorized" });
            return;
        }

        var body = await Body(ctx);
        var conversationId = body.Str("conversationId");
        var model = body.Str("model");
        var text = body.Str("text");
        var regenerateFrom = body.Str("regenerateFrom");
        var editMessageId = body.Str("editMessageId");
        var appendUser = true;
        var persistModel = true;

        if (editMessageId.Length > 0)
        {
            // Editing a prompt continues the conversation from that message:
            // the edit replaces the text and every later turn is dropped.
            if (_rt.Chats.Conversation(conversationId) is null)
            {
                ctx.Response.StatusCode = 404;
                await ctx.Response.WriteAsJsonAsync(new { error = "conversation_not_found" });
                return;
            }
            if (string.IsNullOrWhiteSpace(text))
            {
                ctx.Response.StatusCode = 400;
                await ctx.Response.WriteAsJsonAsync(new { error = "content_required" });
                return;
            }
            if (!_rt.Chats.UpdateMessage(conversationId, editMessageId, text))
            {
                ctx.Response.StatusCode = 404;
                await ctx.Response.WriteAsJsonAsync(new { error = "message_not_found" });
                return;
            }
            _rt.Chats.DeleteAfter(conversationId, editMessageId);
            appendUser = false;
        }
        else if (regenerateFrom.Length > 0)
        {
            if (_rt.Chats.Conversation(conversationId) is null)
            {
                ctx.Response.StatusCode = 404;
                await ctx.Response.WriteAsJsonAsync(new { error = "conversation_not_found" });
                return;
            }
            _rt.Chats.DeleteFrom(conversationId, regenerateFrom);
            var remaining = _rt.Chats.Messages(conversationId);
            var lastUser = remaining.LastOrDefault(message => message.Role == "user");
            if (lastUser is null)
            {
                ctx.Response.StatusCode = 400;
                await ctx.Response.WriteAsJsonAsync(new { error = "nothing_to_regenerate" });
                return;
            }
            text = lastUser.Content;
            appendUser = false;
        }

        var attachmentIds = (body["attachmentIds"] as JsonArray)
            ?.Select(node => node?.ToString() ?? "")
            .Where(id => id.Length > 0)
            .ToList() ?? new List<string>();
        var attachmentText = appendUser ? _rt.Attachments.PromptFor(attachmentIds) : "";
        var composed = attachmentText.Length > 0 ? text + "\n\n" + attachmentText : text;

        var hasImage = appendUser && attachmentIds.Any(id =>
            string.Equals(_rt.Attachments.Get(id)?.Kind, "image", StringComparison.OrdinalIgnoreCase));
        if (AutoModelPicker.IsAuto(model))
        {
            model = AutoModelPicker.Pick(_rt.State, composed, hasImage, "chat");
            if (model.Length == 0)
            {
                ctx.Response.StatusCode = 400;
                await ctx.Response.WriteAsJsonAsync(new { error = "model_required" });
                return;
            }
            // The conversation keeps "auto" so later turns re-evaluate the choice.
            persistModel = false;
        }

        var projectId = body.Str("projectId");
        if (projectId.Length == 0) projectId = _rt.Chats.ProjectOf(conversationId);
        if (projectId.Length > 0) _rt.Chats.SetProject(conversationId, projectId);

        var skillIds = (body["skillIds"] as JsonArray)
            ?.Select(node => node?.ToString() ?? "")
            .Where(id => id.Length > 0)
            .ToList();
        var systemContext = _rt.Projects.PromptFor(projectId) +
                            _rt.Memory.PromptFor(projectId) +
                            _rt.Skills.PromptFor(skillIds);
        var effort = body.Str("reasoningEffort", _rt.State.Settings.ReasoningEffort);

        // Tools are available when the conversation belongs to a project with a
        // real workspace folder. Read-only mode keeps the read tools only.
        IChatTools? chatTools = null;
        IToolRunner? toolRunner = null;
        if (projectId.Length > 0 &&
            _rt.Projects.Get(projectId) is { } project &&
            Workspace.TryOpen(project.WorkspacePath, out var workspace, out _))
        {
            var readonlyMode = _rt.State.Settings.FileAccessLevel == "readonly";
            var runner = new WorkspaceTools(workspace,
                Path.Combine(_rt.Store.DataDir, "chat-actions.log"))
            {
                AllowShell = !readonlyMode && _rt.State.Settings.AllowShellInChat,
                Checkpoints = _rt.Checkpoints,
                PreHook = _rt.State.Settings.PreToolHook,
                PostHook = _rt.State.Settings.PostToolHook,
                RunId = conversationId,
                TaskId = "chat"
            };
            toolRunner = readonlyMode
                ? new MinuAI.Tools.Agents.ReadOnlyTools(runner)
                : runner;
        }

        // MCP tools are available in normal mode, with or without a project.
        if (_rt.State.Settings.FileAccessLevel != "readonly")
        {
            try
            {
                await _rt.McpTools.EnsureAsync(ctx.RequestAborted);
            }
            catch
            {
                // An unreachable MCP server must never block a chat turn.
            }
            if (_rt.McpTools.Names.Count > 0)
                toolRunner = toolRunner is null
                    ? _rt.McpTools
                    : new CompositeTools(toolRunner, _rt.McpTools);
        }

        if (toolRunner is not null)
        {
            chatTools = new WorkspaceChatTools(toolRunner);
            var root = projectId.Length > 0 &&
                       _rt.Projects.Get(projectId) is { } activeProject
                ? activeProject.WorkspacePath
                : "";
            systemContext += "\n\n" + ChatToolPrompt(toolRunner.Names, root,
                _rt.State.Settings.FileAccessLevel == "readonly");
        }

        ctx.Response.StatusCode = 200;
        ctx.Response.ContentType = "text/event-stream; charset=utf-8";
        ctx.Response.Headers.CacheControl = "no-cache";
        ctx.Response.Headers["X-Accel-Buffering"] = "no";
        await ctx.Response.Body.FlushAsync(ctx.RequestAborted);

        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        };

        try
        {
            await foreach (var ev in _rt.Chat.SendAsync(conversationId, model, composed,
                               ctx.RequestAborted, systemContext, effort, appendUser, persistModel,
                               chatTools,
                               FallbackChain.Build(model, _rt.State.Settings.FallbackModels)))
            {
                var payload = JsonSerializer.Serialize(ev, options);
                await ctx.Response.WriteAsync("data: " + payload + "\n\n", ctx.RequestAborted);
                await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
            }
            await ctx.Response.WriteAsync("data: [DONE]\n\n", ctx.RequestAborted);
            await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
        }
        catch (OperationCanceledException)
        {
            // The client closed the stream.
        }
        catch (Exception ex)
        {
            _rt.Store.Log("chat stream failed: " + ex.Message);
            var payload = JsonSerializer.Serialize(
                new ChatEvent("error", ErrorCode: "chat_stream_failed", ErrorMessage: ex.Message), options);
            try
            {
                await ctx.Response.WriteAsync("data: " + payload + "\n\n");
                await ctx.Response.WriteAsync("data: [DONE]\n\n");
            }
            catch
            {
                // The client is gone.
            }
        }
    }

    private IResult Models(HttpContext ctx)
    {
        var scope = Authorize(ctx);
        if (scope is null) return Results.Json(new { error = "invalid_api_key" }, statusCode: 401);
        lock (_rt.Gate)
        {
            var data = ModelResolver.Catalog(_rt.State, scope == "free")
                .Select(m => new
                {
                    id = m.ModelId,
                    @object = "model",
                    owned_by = m.ProviderId,
                    display_name = m.DisplayName,
                    free = m.IsFree
                })
                .ToArray();
            return Results.Json(new { @object = "list", data });
        }
    }

    private async Task ChatCompletions(HttpContext ctx)
    {
        var scope = Authorize(ctx);
        if (scope is null)
        {
            ctx.Response.StatusCode = 401;
            await ctx.Response.WriteAsJsonAsync(new
            {
                error = new { message = "Invalid API key.", type = "invalid_api_key", code = "invalid_api_key" }
            });
            return;
        }

        var body = await Body(ctx);
        var model = body.Str("model");
        var stream = body.Bool("stream");

        if (scope == "free")
        {
            bool free;
            lock (_rt.Gate) free = ModelResolver.IsFree(_rt.State, model);
            if (!free)
            {
                ctx.Response.StatusCode = 403;
                await ctx.Response.WriteAsJsonAsync(new
                {
                    error = new
                    {
                        message = "This key only reaches free models.",
                        type = "free_scope",
                        code = "free_scope"
                    }
                });
                return;
            }
        }

        var result = await _rt.Router.SendAsync(model, body, stream, ctx.RequestAborted);
        if (!result.Ok || result.Upstream is null)
        {
            _rt.Store.Log($"route {model} -> {result.ErrorCode}");
            ctx.Response.StatusCode = result.Status == 0 ? 502 : result.Status;
            await ctx.Response.WriteAsJsonAsync(new
            {
                error = new
                {
                    message = result.ErrorMessage,
                    type = result.ErrorCode,
                    code = result.ErrorCode
                },
                attempts = result.Attempts
            });
            return;
        }

        using var upstream = result.Upstream;
        var anthropic = result.Provider!.Protocol == UpstreamProtocol.Anthropic;

        if (stream)
        {
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "text/event-stream; charset=utf-8";
            ctx.Response.Headers.CacheControl = "no-cache";
            ctx.Response.Headers["X-Accel-Buffering"] = "no";
            await using var source = await upstream.Content.ReadAsStreamAsync(ctx.RequestAborted);
            if (anthropic)
            {
                await AnthropicBridge.StreamAsync(
                    source, ctx.Response.Body, result.ModelId, ctx.RequestAborted);
            }
            else
            {
                await source.CopyToAsync(ctx.Response.Body, ctx.RequestAborted);
            }
            return;
        }

        var raw = await upstream.Content.ReadAsStringAsync(ctx.RequestAborted);
        if (anthropic)
        {
            var converted = AnthropicBridge.Response(raw, result.ModelId);
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsync(converted.ToJsonString(), ctx.RequestAborted);
            return;
        }
        ctx.Response.ContentType = "application/json";
        await ctx.Response.WriteAsync(raw, ctx.RequestAborted);
    }

    // ---------- helpers ----------

    private string? Authorize(HttpContext ctx)
    {
        var header = ctx.Request.Headers.Authorization.ToString();
        var key = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            ? header["Bearer ".Length..].Trim()
            : ctx.Request.Headers["x-api-key"].ToString();
        return _rt.Authorize(key);
    }

    // ---------- cowork ----------

    private IResult CoworkRuns(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        var runs = _rt.CoworkStore.Runs()
            .Select(run => new
            {
                id = run.Id,
                title = run.Title,
                goal = run.Goal,
                workspace = run.Workspace,
                model = run.Model,
                status = run.Status,
                maxParallel = run.MaxParallel,
                allowShell = run.AllowShell,
                createdAt = run.CreatedAt,
                updatedAt = run.UpdatedAt,
                running = _rt.Cowork.IsRunning(run.Id)
            })
            .ToArray();
        return Results.Json(new { runs });
    }

    private async Task<IResult> CreateCoworkRun(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var goal = body.Str("goal").Trim();
        var workspace = body.Str("workspace").Trim();
        var model = body.Str("model").Trim();

        if (goal.Length == 0)
            return Results.Json(new { error = "goal_required" }, statusCode: 400);
        if (AutoModelPicker.IsAuto(model))
            model = AutoModelPicker.Pick(_rt.State, goal, false, "cowork");
        if (model.Length == 0)
            return Results.Json(new { error = "model_required" }, statusCode: 400);
        if (!Workspace.TryOpen(workspace, out _, out var error))
            return Results.Json(new { error }, statusCode: 400);

        var language = body.Str("language", _rt.State.Settings.Language);
        var run = _rt.Cowork.Create(new CoworkRequest(
            body.Str("title"), goal, workspace, model,
            body.Int("maxParallel", 2), body.Bool("allowShell"), language));

        _ = _rt.Cowork.StartAsync(run.Id);
        return Results.Json(new { run = _rt.CoworkStore.Run(run.Id) });
    }

    private IResult CoworkRunDetail(HttpContext ctx, string id)
    {
        if (!Guard(ctx, false)) return Deny();
        var run = _rt.CoworkStore.Run(id);
        if (run is null) return Results.Json(new { error = "run_not_found" }, statusCode: 404);
        return Results.Json(new
        {
            run,
            tasks = _rt.CoworkStore.Tasks(id),
            running = _rt.Cowork.IsRunning(id)
        });
    }

    private IResult KillCoworkRun(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        if (_rt.CoworkStore.Run(id) is null)
            return Results.Json(new { error = "run_not_found" }, statusCode: 404);
        return Results.Json(new { ok = _rt.Cowork.Kill(id) });
    }

    private IResult DeleteCoworkRun(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        if (_rt.Cowork.IsRunning(id))
            return Results.Json(new { error = "run_is_running" }, statusCode: 409);
        return Results.Json(new { ok = _rt.CoworkStore.Delete(id) });
    }

    private async Task CoworkEvents(HttpContext ctx, string id)
    {
        if (!Guard(ctx, false))
        {
            ctx.Response.StatusCode = 401;
            await ctx.Response.WriteAsJsonAsync(new { error = "unauthorized" });
            return;
        }
        if (_rt.CoworkStore.Run(id) is null)
        {
            ctx.Response.StatusCode = 404;
            await ctx.Response.WriteAsJsonAsync(new { error = "run_not_found" });
            return;
        }

        ctx.Response.StatusCode = 200;
        ctx.Response.ContentType = "text/event-stream; charset=utf-8";
        ctx.Response.Headers.CacheControl = "no-cache";
        ctx.Response.Headers["X-Accel-Buffering"] = "no";
        await ctx.Response.Body.FlushAsync(ctx.RequestAborted);

        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        long after = 0;
        try
        {
            while (true)
            {
                var events = _rt.CoworkStore.Events(id, after);
                foreach (var ev in events)
                {
                    after = ev.Seq;
                    await ctx.Response.WriteAsync(
                        "data: " + JsonSerializer.Serialize(ev, options) + "\n\n", ctx.RequestAborted);
                }
                if (events.Count > 0) await ctx.Response.Body.FlushAsync(ctx.RequestAborted);

                var current = _rt.CoworkStore.Run(id);
                var terminal = current is null || current.Status is "done" or "failed" or "killed";
                if (terminal && events.Count == 0) break;
                await Task.Delay(400, ctx.RequestAborted);
            }
            await ctx.Response.WriteAsync("data: [DONE]\n\n", ctx.RequestAborted);
            await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
        }
        catch (OperationCanceledException)
        {
            // The client closed the stream.
        }
    }

    // ---------- computer use ----------

    private IResult ComputerScreenshot(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        ctx.Response.Headers.CacheControl = "no-store";
        return Results.Bytes(_rt.Screen.Screenshot(), "image/png");
    }

    private IResult ComputerRuns(HttpContext ctx)
    {
        if (!Guard(ctx, false)) return Deny();
        var runs = _rt.ComputerStore.Runs()
            .Select(run => new
            {
                id = run.Id,
                goal = run.Goal,
                model = run.Model,
                mode = run.Mode,
                status = run.Status,
                vision = run.Vision,
                createdAt = run.CreatedAt,
                updatedAt = run.UpdatedAt,
                running = _rt.Computer.IsRunning(run.Id)
            })
            .ToArray();
        return Results.Json(new { runs });
    }

    private async Task<IResult> CreateComputerRun(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var goal = body.Str("goal").Trim();
        var model = body.Str("model").Trim();
        if (goal.Length == 0)
            return Results.Json(new { error = "goal_required" }, statusCode: 400);
        if (model.Length == 0)
            return Results.Json(new { error = "model_required" }, statusCode: 400);

        bool vision;
        lock (_rt.Gate)
        {
            var candidate = ModelResolver.Resolve(_rt.State, model).FirstOrDefault();
            vision = candidate is not null && candidate.Provider.Protocol == UpstreamProtocol.OpenAi;
        }

        var run = _rt.Computer.Create(new ComputerRequest(
            goal, model,
            body.Str("mode", "manual") == "auto" ? "auto" : "manual",
            body.Str("language", _rt.State.Settings.Language),
            vision));

        _ = _rt.Computer.StartAsync(run.Id);
        return Results.Json(new { run = _rt.ComputerStore.Run(run.Id) });
    }

    private IResult ComputerRunDetail(HttpContext ctx, string id)
    {
        if (!Guard(ctx, false)) return Deny();
        var run = _rt.ComputerStore.Run(id);
        if (run is null) return Results.Json(new { error = "run_not_found" }, statusCode: 404);
        return Results.Json(new
        {
            run,
            events = _rt.ComputerStore.Events(id, 0),
            running = _rt.Computer.IsRunning(id)
        });
    }

    private IResult KillComputerRun(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        if (_rt.ComputerStore.Run(id) is null)
            return Results.Json(new { error = "run_not_found" }, statusCode: 404);
        return Results.Json(new { ok = _rt.Computer.Kill(id) });
    }

    private async Task<IResult> ConfirmComputerAction(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var actionId = body.Str("actionId");
        if (actionId.Length == 0)
            return Results.Json(new { error = "action_required" }, statusCode: 400);
        return Results.Json(new { ok = _rt.Computer.Confirm(id, actionId, body.Bool("approve")) });
    }

    private IResult DeleteComputerRun(HttpContext ctx, string id)
    {
        if (!Guard(ctx, true)) return Deny();
        if (_rt.Computer.IsRunning(id))
            return Results.Json(new { error = "run_is_running" }, statusCode: 409);
        return Results.Json(new { ok = _rt.ComputerStore.Delete(id) });
    }

    private async Task ComputerEvents(HttpContext ctx, string id)
    {
        if (!Guard(ctx, false))
        {
            ctx.Response.StatusCode = 401;
            await ctx.Response.WriteAsJsonAsync(new { error = "unauthorized" });
            return;
        }
        if (_rt.ComputerStore.Run(id) is null)
        {
            ctx.Response.StatusCode = 404;
            await ctx.Response.WriteAsJsonAsync(new { error = "run_not_found" });
            return;
        }

        ctx.Response.StatusCode = 200;
        ctx.Response.ContentType = "text/event-stream; charset=utf-8";
        ctx.Response.Headers.CacheControl = "no-cache";
        ctx.Response.Headers["X-Accel-Buffering"] = "no";
        await ctx.Response.Body.FlushAsync(ctx.RequestAborted);

        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        long after = 0;
        try
        {
            while (true)
            {
                var events = _rt.ComputerStore.Events(id, after);
                foreach (var ev in events)
                {
                    after = ev.Seq;
                    await ctx.Response.WriteAsync(
                        "data: " + JsonSerializer.Serialize(ev, options) + "\n\n", ctx.RequestAborted);
                }
                if (events.Count > 0) await ctx.Response.Body.FlushAsync(ctx.RequestAborted);

                var current = _rt.ComputerStore.Run(id);
                var terminal = current is null || current.Status is "done" or "failed" or "killed";
                if (terminal && events.Count == 0) break;
                await Task.Delay(400, ctx.RequestAborted);
            }
            await ctx.Response.WriteAsync("data: [DONE]\n\n", ctx.RequestAborted);
            await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
        }
        catch (OperationCanceledException)
        {
            // The client closed the stream.
        }
    }

    private bool Guard(HttpContext ctx, bool mutating)
    {
        if (!_session.Valid(ctx)) return false;
        return !mutating || ctx.Request.Headers["X-MinuAI"].ToString() == "1";
    }

    // ---------- license ----------

    private static bool LicenseExempt(PathString path)
    {
        var value = path.Value ?? "";
        var isApi = value.StartsWith("/admin/api/", StringComparison.OrdinalIgnoreCase);
        var isGateway = value.StartsWith("/v1/", StringComparison.OrdinalIgnoreCase);
        if (!isApi && !isGateway) return true;
        return value.Equals("/admin/api/session", StringComparison.OrdinalIgnoreCase)
            || value.Equals("/admin/api/login", StringComparison.OrdinalIgnoreCase)
            || value.Equals("/admin/api/logout", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("/admin/api/license", StringComparison.OrdinalIgnoreCase);
    }

    private IResult LicenseStatus(HttpContext ctx)
    {
        var check = _rt.License.Current;
        var authed = _session.Valid(ctx);
        var info = check.Info;
        bool eula;
        lock (_rt.Gate) eula = _rt.State.Settings.EulaAcceptedAt is not null;
        return Results.Json(new
        {
            required = _rt.License.Required,
            valid = check.Valid,
            state = check.State.ToString(),
            edition = _rt.Edition,
            machineId = _rt.License.MachineId,
            eulaAccepted = eula,
            serverUrl = authed ? _rt.State.Settings.LicenseServerUrl : null,
            customer = authed ? info?.Customer : null,
            email = authed ? info?.Email : null,
            licenseId = authed ? info?.LicenseId : null,
            expiresAt = authed ? info?.ExpiresAt : null,
            seats = authed ? info?.Seats : null,
            features = authed ? info?.Features : null
        });
    }

    private async Task<IResult> ActivateLicense(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var check = _rt.License.Activate(body.Str("key"));
        if (!check.Valid)
        {
            return Results.Json(new
            {
                ok = false,
                state = check.State.ToString(),
                error = LicenseCode(check.State)
            }, statusCode: 400);
        }
        lock (_rt.Gate)
        {
            _rt.State.Settings.EulaAcceptedAt ??= DateTimeOffset.UtcNow;
            _rt.Save();
        }
        return Results.Json(new { ok = true, state = "Valid", edition = _rt.Edition });
    }

    private IResult ClearLicense(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        _rt.License.Clear();
        return Results.Json(new { ok = true });
    }

    private async Task<IResult> ActivateLicenseOnline(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var body = await Body(ctx);
        var serverUrl = body.Str("serverUrl").Trim();
        var key = body.Str("key").Trim();
        var result = await _rt.License.ActivateOnlineAsync(serverUrl, key, _rt.Version);
        if (!result.Ok)
        {
            return Results.Json(new
            {
                ok = false,
                error = result.Error ?? "license_invalid",
                state = result.Check.State.ToString()
            }, statusCode: 400);
        }
        lock (_rt.Gate)
        {
            _rt.State.Settings.LicenseServerUrl = serverUrl;
            _rt.State.Settings.EulaAcceptedAt ??= DateTimeOffset.UtcNow;
            _rt.Save();
        }
        return Results.Json(new
        {
            ok = true,
            edition = _rt.Edition,
            customer = result.Check.Info?.Customer,
            expiresAt = result.Check.Info?.ExpiresAt
        });
    }

    private async Task<IResult> RevalidateLicense(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        var check = await _rt.License.RevalidateAsync(_rt.Version);
        return Results.Json(new { ok = check.Valid, state = check.State.ToString() });
    }

    private async Task<IResult> AcceptEula(HttpContext ctx)
    {
        if (!Guard(ctx, true)) return Deny();
        await Body(ctx);
        lock (_rt.Gate)
        {
            _rt.State.Settings.EulaAcceptedAt = DateTimeOffset.UtcNow;
            _rt.Save();
        }
        return Results.Json(new { ok = true });
    }

    private static string LicenseCode(LicenseState state) => state switch
    {
        LicenseState.Missing => "license_missing",
        LicenseState.Malformed => "license_malformed",
        LicenseState.BadSignature => "license_bad_signature",
        LicenseState.UnsupportedVersion => "license_version",
        LicenseState.WrongEdition => "license_wrong_edition",
        LicenseState.WrongMachine => "license_wrong_machine",
        LicenseState.Expired => "license_expired",
        LicenseState.Revoked => "license_revoked",
        _ => "license_invalid"
    };

    private static IResult Deny() =>
        Results.Json(new { error = "unauthorized" }, statusCode: 401);

    private static async Task<JsonObject> Body(HttpContext ctx)
    {
        try
        {
            return await JsonNode.ParseAsync(ctx.Request.Body) as JsonObject ?? new JsonObject();
        }
        catch
        {
            return new JsonObject();
        }
    }

    private (int Providers, int Models) Counts()
    {
        lock (_rt.Gate) return (_rt.State.Providers.Count, _rt.State.Models.Count);
    }

    private static object ProviderView(Provider provider) => new
    {
        provider.Id,
        provider.Name,
        provider.PresetId,
        protocol = provider.Protocol == UpstreamProtocol.Anthropic ? "anthropic" : "openai",
        provider.BaseUrl,
        provider.Enabled,
        provider.TimeoutSeconds,
        provider.MaxRetries,
        health = provider.Health.ToString().ToLowerInvariant(),
        provider.LastError,
        provider.Requests,
        provider.Failures,
        accounts = provider.Accounts.Select(AccountView).ToArray()
    };

    private static object AccountView(Account account) => new
    {
        account.Id,
        account.Name,
        account.Enabled,
        hasKey = account.Secret.Length > 0,
        health = account.Health.ToString().ToLowerInvariant(),
        account.LastError,
        cooling = account.CoolingDown,
        account.Requests,
        account.Failures
    };

    private static object KeyView(ClientKey key) => new
    {
        key.Id,
        key.Name,
        key.Prefix,
        key.Scope,
        key.CreatedAt,
        key.LastUsedAt,
        key.Revoked
    };

    private static int CountModels(string json)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject root) return 0;
            if (root["data"] is JsonArray data) return data.Count;
            if (root["models"] is JsonArray models) return models.Count;
        }
        catch
        {
            // not JSON
        }
        return 0;
    }

    private static string Snippet(string text)
    {
        var clean = text.Replace('\n', ' ').Replace('\r', ' ').Trim();
        return clean.Length <= 240 ? clean : clean[..240] + "…";
    }
}
