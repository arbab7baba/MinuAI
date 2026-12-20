using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MinuAI.Core.Security;

public sealed class GoogleAccount
{
    public string Id { get; set; } = "gg_" + Guid.NewGuid().ToString("n")[..12];
    public string Sub { get; set; } = "";
    public string Email { get; set; } = "";
    public string Name { get; set; } = "";
    public string Picture { get; set; } = "";
    public string SealedAccessToken { get; set; } = "";
    public string SealedRefreshToken { get; set; } = "";
    public long ExpiresAt { get; set; }
    public long AddedAt { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
}

public sealed record GoogleAccountView(
    string Id,
    string Email,
    string Name,
    string Picture,
    bool Active,
    long AddedAt,
    long ExpiresAt);

public sealed class GoogleAccountsData
{
    public string ClientId { get; set; } = "";
    public string SealedClientSecret { get; set; } = "";
    public string ActiveId { get; set; } = "";
    public List<GoogleAccount> Accounts { get; set; } = new();
}

/// <summary>
/// Manages multiple signed-in Google/Gmail accounts using real OAuth 2.0
/// (Authorization Code + PKCE S256). Tokens and client secrets are sealed on
/// disk with Windows DPAPI (Vault) and are never returned to the UI.
/// </summary>
public sealed class GoogleAccountStore
{
    private const string AuthEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
    private const string TokenEndpoint = "https://oauth2.googleapis.com/token";
    private const string UserInfoEndpoint = "https://openidconnect.googleapis.com/v1/userinfo";
    private const string DefaultScope = "openid email profile";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private readonly string _path;
    private readonly object _gate = new();
    private GoogleAccountsData _data;

    public GoogleAccountStore(string dataDir)
    {
        Directory.CreateDirectory(dataDir);
        _path = Path.Combine(dataDir, "google-accounts.json");
        _data = Load();
    }

    public string ClientId
    {
        get
        {
            lock (_gate)
            {
                if (!string.IsNullOrWhiteSpace(_data.ClientId)) return _data.ClientId;
                return Environment.GetEnvironmentVariable("MINUAI_GOOGLE_CLIENT_ID") ?? "";
            }
        }
    }

    public bool ClientIdConfigured => !string.IsNullOrWhiteSpace(ClientId);

    public void SaveConfig(string clientId, string? clientSecret = null)
    {
        lock (_gate)
        {
            _data.ClientId = (clientId ?? "").Trim();
            if (clientSecret is not null)
                _data.SealedClientSecret = string.IsNullOrWhiteSpace(clientSecret)
                    ? ""
                    : Vault.Protect(clientSecret.Trim());
            Save();
        }
    }

    public string UnsealClientSecret()
    {
        lock (_gate)
        {
            if (!string.IsNullOrEmpty(_data.SealedClientSecret))
                return Vault.Unprotect(_data.SealedClientSecret);
            return Environment.GetEnvironmentVariable("MINUAI_GOOGLE_CLIENT_SECRET") ?? "";
        }
    }

    public List<GoogleAccountView> List()
    {
        lock (_gate)
        {
            return _data.Accounts
                .OrderByDescending(a => a.Id == _data.ActiveId)
                .ThenByDescending(a => a.AddedAt)
                .Select(a => new GoogleAccountView(
                    a.Id, a.Email, a.Name, a.Picture, a.Id == _data.ActiveId, a.AddedAt, a.ExpiresAt))
                .ToList();
        }
    }

    public GoogleAccountView? Active()
    {
        lock (_gate)
        {
            var found = _data.Accounts.FirstOrDefault(a => a.Id == _data.ActiveId)
                ?? _data.Accounts.FirstOrDefault();
            return found is null
                ? null
                : new GoogleAccountView(
                    found.Id, found.Email, found.Name, found.Picture, true, found.AddedAt, found.ExpiresAt);
        }
    }

    public GoogleAccount Upsert(
        string sub,
        string email,
        string name,
        string picture,
        string accessToken,
        string refreshToken,
        long expiresInSeconds)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        lock (_gate)
        {
            var existing = _data.Accounts.FirstOrDefault(a =>
                (!string.IsNullOrEmpty(sub) && a.Sub == sub) ||
                (!string.IsNullOrEmpty(email) && string.Equals(a.Email, email, StringComparison.OrdinalIgnoreCase)));

            if (existing is null)
            {
                existing = new GoogleAccount { AddedAt = now };
                _data.Accounts.Add(existing);
            }

            existing.Sub = sub;
            existing.Email = email;
            existing.Name = name;
            existing.Picture = picture;
            if (!string.IsNullOrEmpty(accessToken))
                existing.SealedAccessToken = Vault.Protect(accessToken);
            if (!string.IsNullOrEmpty(refreshToken))
                existing.SealedRefreshToken = Vault.Protect(refreshToken);
            existing.ExpiresAt = expiresInSeconds > 0 ? now + expiresInSeconds : now + 3600;
            _data.ActiveId = existing.Id;
            Save();
            return existing;
        }
    }

    public bool SwitchTo(string id)
    {
        lock (_gate)
        {
            var exists = _data.Accounts.Any(a => a.Id == id);
            if (!exists) return false;
            _data.ActiveId = id;
            Save();
            return true;
        }
    }

    public bool Remove(string id)
    {
        lock (_gate)
        {
            var removed = _data.Accounts.RemoveAll(a => a.Id == id) > 0;
            if (!removed) return false;
            if (_data.ActiveId == id)
                _data.ActiveId = _data.Accounts.FirstOrDefault()?.Id ?? "";
            Save();
            return true;
        }
    }

    public static (string Verifier, string Challenge) GeneratePkce()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        var verifier = Base64Url(bytes);
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        return (verifier, challenge);
    }

    public static string BuildAuthorizationUrl(
        string clientId, string redirectUri, string state, string codeChallenge)
    {
        var query = new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["redirect_uri"] = redirectUri,
            ["response_type"] = "code",
            ["scope"] = DefaultScope,
            ["state"] = state,
            ["code_challenge"] = codeChallenge,
            ["code_challenge_method"] = "S256",
            ["access_type"] = "offline",
            ["prompt"] = "select_account"
        };
        return AuthEndpoint + "?" + string.Join("&", query.Select(kv =>
            Uri.EscapeDataString(kv.Key) + "=" + Uri.EscapeDataString(kv.Value)));
    }

    public async Task<(bool Ok, GoogleAccountView? Account, string Error)> ExchangeCodeAsync(
        string code, string redirectUri, string codeVerifier, CancellationToken ct)
    {
        var clientId = ClientId;
        if (string.IsNullOrWhiteSpace(clientId))
            return (false, null, "google_client_id_required");

        var form = new Dictionary<string, string>
        {
            ["code"] = code,
            ["client_id"] = clientId,
            ["redirect_uri"] = redirectUri,
            ["grant_type"] = "authorization_code",
            ["code_verifier"] = codeVerifier
        };
        var secret = UnsealClientSecret();
        if (!string.IsNullOrWhiteSpace(secret))
            form["client_secret"] = secret;

        try
        {
            using var tokenRes = await Http.PostAsync(TokenEndpoint, new FormUrlEncodedContent(form), ct);
            var tokenBody = await tokenRes.Content.ReadAsStringAsync(ct);
            if (!tokenRes.IsSuccessStatusCode)
                return (false, null, "google_token_http_" + (int)tokenRes.StatusCode);

            var tokenJson = JsonNode.Parse(tokenBody) as JsonObject;
            var accessToken = tokenJson?["access_token"]?.ToString() ?? "";
            var refreshToken = tokenJson?["refresh_token"]?.ToString() ?? "";
            var expiresIn = tokenJson?["expires_in"]?.GetValue<long>() ?? 3600;
            if (string.IsNullOrEmpty(accessToken))
                return (false, null, "google_missing_access_token");

            using var userReq = new HttpRequestMessage(HttpMethod.Get, UserInfoEndpoint);
            userReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using var userRes = await Http.SendAsync(userReq, ct);
            var userBody = await userRes.Content.ReadAsStringAsync(ct);
            if (!userRes.IsSuccessStatusCode)
                return (false, null, "google_userinfo_http_" + (int)userRes.StatusCode);

            var userJson = JsonNode.Parse(userBody) as JsonObject;
            var sub = userJson?["sub"]?.ToString() ?? "";
            var email = userJson?["email"]?.ToString() ?? "";
            var name = userJson?["name"]?.ToString() ?? email;
            var picture = userJson?["picture"]?.ToString() ?? "";
            if (string.IsNullOrEmpty(email))
                return (false, null, "google_missing_email");

            var saved = Upsert(sub, email, name, picture, accessToken, refreshToken, expiresIn);
            return (true, new GoogleAccountView(
                saved.Id, saved.Email, saved.Name, saved.Picture, true, saved.AddedAt, saved.ExpiresAt), "");
        }
        catch (Exception ex)
        {
            return (false, null, "google_oauth_failed: " + ex.GetType().Name);
        }
    }

    private GoogleAccountsData Load()
    {
        try
        {
            if (!File.Exists(_path)) return new GoogleAccountsData();
            var json = File.ReadAllText(_path, Encoding.UTF8);
            return JsonSerializer.Deserialize<GoogleAccountsData>(json) ?? new GoogleAccountsData();
        }
        catch
        {
            return new GoogleAccountsData();
        }
    }

    private void Save()
    {
        var tmp = _path + ".tmp";
        var json = JsonSerializer.Serialize(_data, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(tmp, json, new UTF8Encoding(false));
        File.Move(tmp, _path, overwrite: true);
    }

    private static string Base64Url(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
