using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using MinuAI.Core.Security;

namespace MinuAI.Core.Gateway;

public sealed record RouteAttempt(
    string ProviderId,
    string ProviderName,
    string ModelId,
    string Status,
    string Reason,
    long Ms);

public sealed record RouteResult(
    bool Ok,
    HttpResponseMessage? Upstream,
    Provider? Provider,
    Account? Account,
    string ModelId,
    int Status,
    string ErrorCode,
    string ErrorMessage,
    IReadOnlyList<RouteAttempt> Attempts)
{
    public static RouteResult Fail(int status, string code, string message,
        IReadOnlyList<RouteAttempt> attempts) =>
        new(false, null, null, null, "", status, code, message, attempts);
}

/// <summary>
/// Picks a provider/account for a model, translates the body to the upstream
/// protocol, and fails over across accounts on quota, auth and server errors.
/// </summary>
public sealed class Router
{
    private readonly AppState _state;
    private readonly Store _store;
    private readonly HttpClient _http;
    private readonly Dictionary<string, int> _rotation = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    public Router(AppState state, Store store)
    {
        _state = state;
        _store = store;
        _http = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(3),
            UseProxy = true,
            Proxy = new SettingsProxy(() =>
                (_state.Settings.ProxyUrl, _state.Settings.ProxyBypassLocal))
        })
        { Timeout = Timeout.InfiniteTimeSpan };
    }

    public async Task<RouteResult> SendAsync(
        string requestedModel, JsonObject openAiBody, bool stream, CancellationToken ct)
    {
        var candidates = ModelResolver.Resolve(_state, requestedModel);
        var attempts = new List<RouteAttempt>();
        if (candidates.Count == 0)
            return RouteResult.Fail(404, "model_not_found",
                $"Model '{requestedModel}' is not available. Add a provider or model first.", attempts);

        RouteResult? last = null;
        foreach (var candidate in candidates)
        {
            var provider = candidate.Provider;
            var accounts = _state.UsableAccounts(provider).ToList();
            if (accounts.Count == 0)
            {
                attempts.Add(new RouteAttempt(provider.Id, provider.Name, candidate.ModelId,
                    "no_account", "No enabled account with a key.", 0));
                last = RouteResult.Fail(503, "no_account",
                    $"Provider '{provider.Name}' has no usable account.", attempts.ToList());
                continue;
            }

            var tries = Math.Max(1, Math.Min(provider.MaxRetries + 1, accounts.Count * 2));
            for (var attempt = 0; attempt < tries; attempt++)
            {
                var account = NextAccount(provider, accounts);
                if (account is null) break;

                var body = Translate(provider.Protocol, openAiBody, candidate.ModelId, stream);
                var started = Stopwatch.StartNew();
                HttpResponseMessage response;
                try
                {
                    response = await PostAsync(provider, account, body, ct);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    account.Failures++;
                    account.CooldownUntil = DateTimeOffset.UtcNow.AddSeconds(20);
                    account.LastError = "timeout";
                    attempts.Add(new RouteAttempt(provider.Id, provider.Name, candidate.ModelId,
                        "timeout", $"No response in {provider.TimeoutSeconds}s.", started.ElapsedMilliseconds));
                    last = RouteResult.Fail(504, "upstream_timeout",
                        $"Provider '{provider.Name}' timed out.", attempts.ToList());
                    continue;
                }
                catch (Exception ex)
                {
                    account.Failures++;
                    account.CooldownUntil = DateTimeOffset.UtcNow.AddSeconds(15);
                    account.LastError = ex.Message;
                    attempts.Add(new RouteAttempt(provider.Id, provider.Name, candidate.ModelId,
                        "unreachable", ex.Message, started.ElapsedMilliseconds));
                    last = RouteResult.Fail(502, "upstream_unreachable",
                        $"Could not reach '{provider.Name}'.", attempts.ToList());
                    continue;
                }

                provider.Requests++;
                account.Requests++;
                if (response.IsSuccessStatusCode)
                {
                    provider.Health = HealthState.Ok;
                    provider.LastError = "";
                    account.Health = HealthState.Ok;
                    account.LastError = "";
                    attempts.Add(new RouteAttempt(provider.Id, provider.Name, candidate.ModelId,
                        "ok", "", started.ElapsedMilliseconds));
                    return new RouteResult(true, response, provider, account, candidate.ModelId,
                        (int)response.StatusCode, "", "", attempts);
                }

                var status = (int)response.StatusCode;
                var detail = await ReadSnippetAsync(response, ct);
                response.Dispose();
                provider.Failures++;
                account.Failures++;
                provider.LastError = $"HTTP {status}";
                account.LastError = $"HTTP {status}";

                if (status == 429)
                {
                    account.CooldownUntil = DateTimeOffset.UtcNow.AddSeconds(60);
                    account.Health = HealthState.Warning;
                    attempts.Add(new RouteAttempt(provider.Id, provider.Name, candidate.ModelId,
                        "quota", "HTTP 429.", started.ElapsedMilliseconds));
                    last = RouteResult.Fail(429, "rate_limited",
                        $"'{provider.Name}' is rate limited; another account will be tried.", attempts.ToList());
                    continue;
                }
                if (status is 401 or 403)
                {
                    account.CooldownUntil = DateTimeOffset.UtcNow.AddSeconds(300);
                    account.Health = HealthState.Error;
                    attempts.Add(new RouteAttempt(provider.Id, provider.Name, candidate.ModelId,
                        "auth", $"HTTP {status} rejected the key.", started.ElapsedMilliseconds));
                    last = RouteResult.Fail(status, "upstream_auth",
                        $"'{provider.Name}' rejected the key (HTTP {status}).", attempts.ToList());
                    continue;
                }
                if (status >= 500)
                {
                    account.CooldownUntil = DateTimeOffset.UtcNow.AddSeconds(20);
                    attempts.Add(new RouteAttempt(provider.Id, provider.Name, candidate.ModelId,
                        "upstream_5xx", $"HTTP {status}.", started.ElapsedMilliseconds));
                    last = RouteResult.Fail(502, "upstream_error",
                        $"'{provider.Name}' returned HTTP {status}: {Snippet(detail)}", attempts.ToList());
                    continue;
                }

                attempts.Add(new RouteAttempt(provider.Id, provider.Name, candidate.ModelId,
                    "bad_request", $"HTTP {status}: {Snippet(detail)}", started.ElapsedMilliseconds));
                return RouteResult.Fail(status, "upstream_rejected", Snippet(detail), attempts);
            }
        }

        return last ?? RouteResult.Fail(502, "no_route",
            "No provider could serve this request.", attempts);
    }

    public static JsonObject Translate(
        UpstreamProtocol protocol, JsonObject openAiBody, string model, bool stream)
    {
        var body = protocol == UpstreamProtocol.Anthropic
            ? AnthropicBridge.Request(openAiBody, model)
            : (JsonObject)openAiBody.DeepClone();
        body["model"] = model;
        if (stream) body["stream"] = true;
        return body;
    }

    private Account? NextAccount(Provider provider, List<Account> accounts)
    {
        if (accounts.Count == 0) return null;
        int index;
        lock (_gate)
        {
            _rotation.TryGetValue(provider.Id, out var current);
            index = current % accounts.Count;
            _rotation[provider.Id] = (current + 1) % int.MaxValue;
        }
        return accounts[index];
    }

    private async Task<HttpResponseMessage> PostAsync(
        Provider provider, Account account, JsonObject body, CancellationToken ct)
    {
        var key = Vault.Unprotect(account.Secret);
        var url = provider.BaseUrl.TrimEnd('/') + "/chat/completions";
        if (provider.Protocol == UpstreamProtocol.Anthropic)
            url = provider.BaseUrl.TrimEnd('/') + "/messages";

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(5, provider.TimeoutSeconds)));

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")
        };
        if (provider.Protocol == UpstreamProtocol.Anthropic)
        {
            request.Headers.TryAddWithoutValidation("x-api-key", key);
            request.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
        }
        else
        {
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
        }
        request.Headers.TryAddWithoutValidation("accept-encoding", "identity");
        return await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
    }

    private static async Task<string> ReadSnippetAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var text = await response.Content.ReadAsStringAsync(ct);
            return text.Length <= 400 ? text : text[..400];
        }
        catch
        {
            return "";
        }
    }

    private static string Snippet(string text)
    {
        var clean = text.Replace('\n', ' ').Replace('\r', ' ').Trim();
        return clean.Length <= 240 ? clean : clean[..240] + "…";
    }
}
