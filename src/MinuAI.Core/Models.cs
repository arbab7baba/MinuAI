namespace MinuAI.Core;

/// <summary>Wire protocol spoken by an upstream provider.</summary>
public enum UpstreamProtocol
{
    OpenAi,
    Anthropic
}

public enum HealthState
{
    Unknown,
    Ok,
    Warning,
    Error,
    Disabled
}

/// <summary>One credential of a provider. The secret is DPAPI-protected.</summary>
public sealed class Account
{
    public string Id { get; set; } = Ids.New("acc");
    public string Name { get; set; } = "";
    public string Secret { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public HealthState Health { get; set; } = HealthState.Unknown;
    public string LastError { get; set; } = "";
    public DateTimeOffset? CooldownUntil { get; set; }
    public long Requests { get; set; }
    public long Failures { get; set; }

    public bool CoolingDown => CooldownUntil is { } until && until > DateTimeOffset.UtcNow;
}

/// <summary>An upstream API endpoint plus its accounts.</summary>
public sealed class Provider
{
    public string Id { get; set; } = Ids.New("prv");
    public string Name { get; set; } = "New provider";
    public string PresetId { get; set; } = "custom";
    public UpstreamProtocol Protocol { get; set; } = UpstreamProtocol.OpenAi;
    public string BaseUrl { get; set; } = "https://api.openai.com/v1";
    public bool Enabled { get; set; } = true;
    public int TimeoutSeconds { get; set; } = 120;
    public int MaxRetries { get; set; } = 2;
    public List<Account> Accounts { get; set; } = new();
    public HealthState Health { get; set; } = HealthState.Unknown;
    public string LastError { get; set; } = "";
    public long Requests { get; set; }
    public long Failures { get; set; }
}

/// <summary>A model exposed by the local gateway.</summary>
public sealed class ModelEntry
{
    public string ProviderId { get; set; } = "";
    public string ModelId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public bool IsFree { get; set; }
    public bool Manual { get; set; }
}

/// <summary>A local gateway key. Only the hash and the sealed value are stored.</summary>
public sealed class ClientKey
{
    public string Id { get; set; } = Ids.New("key");
    public string Name { get; set; } = "New key";
    public string Sealed { get; set; } = "";
    public string Hash { get; set; } = "";
    public string Prefix { get; set; } = "";
    /// <summary>"all" or "free".</summary>
    public string Scope { get; set; } = "all";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastUsedAt { get; set; }
    public bool Revoked { get; set; }
}

public sealed class Settings
{
    public int Port { get; set; } = 20130;
    public string Language { get; set; } = "fa";
    public string Theme { get; set; } = "system";
    public bool RequireKeyForLocalhost { get; set; } = true;
    public bool OpenBrowserOnStart { get; set; } = true;
    public bool StartWithWindows { get; set; }
    /// <summary>"" (leave to the provider), "low", "medium" or "high".</summary>
    public string ReasoningEffort { get; set; } = "";
    /// <summary>"workspace" (agent may write inside the workspace) or "readonly".</summary>
    public string FileAccessLevel { get; set; } = "workspace";
    /// <summary>"manual" (ask before risky actions) or "auto".</summary>
    public string ConfirmPolicy { get; set; } = "manual";
    /// <summary>Let a Goal run shell commands inside its workspace.</summary>
    public bool AllowShellInGoals { get; set; }
    /// <summary>Let a chat inside a project run shell commands in its workspace.</summary>
    public bool AllowShellInChat { get; set; }
    /// <summary>Comma-separated model ids tried when the chosen model cannot serve a turn.</summary>
    public string FallbackModels { get; set; } = "";

    /// <summary>Shell commands run before/after every agent tool call.</summary>
    public string PreToolHook { get; set; } = "";
    public string PostToolHook { get; set; } = "";

    /// <summary>Signed update manifest and the RSA public key (SPKI, base64).</summary>
    public string UpdateFeedUrl { get; set; } = "";
    public string UpdatePublicKey { get; set; } = "";

    /// <summary>Optional HTTP(S) proxy for upstream model requests, e.g. http://127.0.0.1:1080.</summary>
    public string ProxyUrl { get; set; } = "";
    public bool ProxyBypassLocal { get; set; } = true;

    /// <summary>Remote skill index for the marketplace tab.</summary>
    public string MarketplaceUrl { get; set; } = "";
    public string MarketplacePublicKey { get; set; } = "";
    public string WebSearchProvider { get; set; } = "";
    /// <summary>DPAPI-sealed search key; never plaintext.</summary>
    public string WebSearchKey { get; set; } = "";
    public string ImageProviderId { get; set; } = "";
    public string ImageModel { get; set; } = "";
    public int BrowserPort { get; set; } = 9222;
    /// <summary>auto | chrome | edge | brave | opera | vivaldi | chromium | firefox | custom</summary>
    public string BrowserKind { get; set; } = "auto";
    /// <summary>Explicit executable path used when BrowserKind == "custom".</summary>
    public string BrowserPath { get; set; } = "";
    public bool NotifyOnFinish { get; set; } = true;
    public string DefaultProjectId { get; set; } = "";
    /// <summary>UTC time the terms of use were accepted; null until accepted.</summary>
    public DateTimeOffset? EulaAcceptedAt { get; set; }
    /// <summary>Base URL of the license server used for online activation.</summary>
    public string LicenseServerUrl { get; set; } = "";
}

public sealed class PasswordRecord
{
    public string Salt { get; set; } = "";
    public string Hash { get; set; } = "";
    public int Iterations { get; set; } = 210_000;
}

public sealed class AppState
{
    public int SchemaVersion { get; set; } = 1;
    public List<Provider> Providers { get; set; } = new();
    public List<ModelEntry> Models { get; set; } = new();
    public List<ClientKey> ClientKeys { get; set; } = new();
    public Settings Settings { get; set; } = new();
    public PasswordRecord? Password { get; set; }
    /// <summary>The signed commercial license text, or empty.</summary>
    public string License { get; set; } = "";

    public Provider? Provider(string id) => Providers.FirstOrDefault(p => p.Id == id);

    public IEnumerable<Account> UsableAccounts(Provider provider) =>
        provider.Accounts.Where(a => a.Enabled && !a.CoolingDown && a.Secret.Length > 0);
}

public static class Ids
{
    public static string New(string prefix) =>
        prefix + "_" + Guid.NewGuid().ToString("n")[..12];
}
