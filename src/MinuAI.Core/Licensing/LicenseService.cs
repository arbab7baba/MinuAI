using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace MinuAI.Core.Licensing;

public sealed record OnlineResult(bool Ok, string? Error, LicenseCheck Check);

/// <summary>Loads, verifies and stores the license for this install.</summary>
public sealed class LicenseService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    private readonly Store _store;
    private readonly AppState _state;
    private readonly string? _publicKey;
    private readonly object _gate = new();
    private LicenseCheck _current;
    private LicenseState? _serverDenied;
    private DateTimeOffset _lastProbe = DateTimeOffset.MinValue;

    public LicenseService(Store store, AppState state, string? publicKey = null)
    {
        _store = store;
        _state = state;
        _publicKey = publicKey ?? LicensePublicKey.Value;
        _current = Evaluate(state.License);
    }

    public string MachineId => Licensing.MachineId.Current;

    public bool Required => LicensePolicy.Required;

    /// <summary>True when the app may be used: either no license is required, or it is valid.</summary>
    public bool AllowsUse => !Required || Current.Valid;

    public LicenseCheck Current
    {
        get
        {
            lock (_gate)
            {
                // A rejection from the license server outranks the local token: the signature may
                // still be valid, but the seller has revoked or expired the license.
                if (_serverDenied is { } denied) return LicenseCheck.Fail(denied, "server_rejected");
                if (_current.Valid) return _current;
                // An administrator may drop license.key while the app is running.
                var now = DateTimeOffset.UtcNow;
                if (now - _lastProbe < TimeSpan.FromSeconds(2)) return _current;
                _lastProbe = now;
                _current = Evaluate(_state.License);
                return _current;
            }
        }
    }

    public LicenseCheck Activate(string token)
    {
        var check = Evaluate(token);
        if (!check.Valid) return check;
        lock (_store)
        {
            _state.License = token.Trim();
            _store.Save(_state);
        }
        lock (_gate)
        {
            _serverDenied = null;
            _current = check;
        }
        return check;
    }

    public void Clear()
    {
        try
        {
            var path = Path.Combine(_store.DataDir, "license.key");
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // the state below still removes the license
        }
        lock (_store)
        {
            _state.License = "";
            _store.Save(_state);
        }
        lock (_gate)
        {
            _serverDenied = null;
            _current = Evaluate("");
        }
    }

    public LicenseCheck Reload()
    {
        lock (_gate)
        {
            _serverDenied = null;
            _current = Evaluate(_state.License);
            _lastProbe = DateTimeOffset.UtcNow;
            return _current;
        }
    }

    /// <summary>Asks the license server for a signed token and stores it on success.</summary>
    public async Task<OnlineResult> ActivateOnlineAsync(
        string serverUrl, string key, string appVersion, CancellationToken ct = default)
    {
        var endpoint = Endpoint(serverUrl, "/api/v1/activate");
        if (endpoint is null)
            return new OnlineResult(false, "invalid_server_url", LicenseCheck.Fail(LicenseState.Missing));
        try
        {
            var body = JsonSerializer.Serialize(new
            {
                key = key?.Trim() ?? "",
                machineId = MachineId,
                appVersion
            });
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await Http.PostAsync(endpoint, content, ct);
            var text = await response.Content.ReadAsStringAsync(ct);
            using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);
            var root = document.RootElement;
            if (!response.IsSuccessStatusCode)
            {
                var error = root.TryGetProperty("error", out var node) ? node.GetString() : null;
                return new OnlineResult(false, error ?? "server_error",
                    LicenseCheck.Fail(LicenseState.Missing));
            }
            var token = root.TryGetProperty("token", out var tokenNode) ? tokenNode.GetString() : null;
            if (string.IsNullOrWhiteSpace(token))
                return new OnlineResult(false, "server_error", LicenseCheck.Fail(LicenseState.Missing));
            var check = Activate(token);
            return check.Valid
                ? new OnlineResult(true, null, check)
                : new OnlineResult(false, "license_invalid", check);
        }
        catch (Exception)
        {
            return new OnlineResult(false, "server_unreachable", LicenseCheck.Fail(LicenseState.Missing));
        }
    }

    /// <summary>Best-effort check with the license server; a rejection marks the license revoked.</summary>
    public async Task<LicenseCheck> RevalidateAsync(string appVersion, CancellationToken ct = default)
    {
        string serverUrl;
        string token;
        lock (_store)
        {
            serverUrl = _state.Settings.LicenseServerUrl;
            token = _state.License;
        }
        if (string.IsNullOrWhiteSpace(serverUrl) || string.IsNullOrWhiteSpace(token)) return Current;
        var endpoint = Endpoint(serverUrl, "/api/v1/validate");
        if (endpoint is null) return Current;
        try
        {
            var body = JsonSerializer.Serialize(new { token, machineId = MachineId, appVersion });
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await Http.PostAsync(endpoint, content, ct);
            var text = await response.Content.ReadAsStringAsync(ct);
            using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);
            var root = document.RootElement;
            var ok = response.IsSuccessStatusCode &&
                     root.TryGetProperty("ok", out var okNode) && okNode.ValueKind == JsonValueKind.True;
            if (ok)
            {
                lock (_gate)
                {
                    _serverDenied = null;
                    _current = Evaluate(_state.License);
                    _lastProbe = DateTimeOffset.UtcNow;
                    return _current;
                }
            }
            var reason = root.TryGetProperty("state", out var stateNode)
                ? stateNode.GetString()
                : null;
            var state = string.Equals(reason, "expired", StringComparison.OrdinalIgnoreCase)
                ? LicenseState.Expired
                : LicenseState.Revoked;
            lock (_gate)
            {
                _serverDenied = state;
                _current = LicenseCheck.Fail(state, "server_rejected");
            }
            return _current;
        }
        catch
        {
            // A network problem must not lock the user out.
            return Current;
        }
    }

    private static Uri? Endpoint(string serverUrl, string path)
    {
        if (string.IsNullOrWhiteSpace(serverUrl)) return null;
        if (!Uri.TryCreate(serverUrl.Trim(), UriKind.Absolute, out var baseUri)) return null;
        if (baseUri.Scheme is not ("http" or "https")) return null;
        return new Uri(baseUri, path);
    }

    private LicenseCheck Evaluate(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            var fromFile = ReadLicenseFile();
            if (fromFile is not null)
            {
                _state.License = fromFile;
                token = fromFile;
            }
        }
        if (string.IsNullOrWhiteSpace(token)) return LicenseCheck.Fail(LicenseState.Missing);
        if (string.IsNullOrWhiteSpace(_publicKey))
            return LicenseCheck.Fail(LicenseState.BadSignature, "no_public_key");
        return LicenseVerifier.Verify(token, _publicKey, MachineId, DateTimeOffset.UtcNow);
    }

    /// <summary>Lets an administrator drop <c>license.key</c> next to the data folder.</summary>
    private string? ReadLicenseFile()
    {
        try
        {
            var path = Path.Combine(_store.DataDir, "license.key");
            if (!File.Exists(path)) return null;
            var text = File.ReadAllText(path).Trim();
            return text.Length > 0 ? text : null;
        }
        catch
        {
            return null;
        }
    }
}
