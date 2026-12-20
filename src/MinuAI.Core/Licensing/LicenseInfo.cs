namespace MinuAI.Core.Licensing;

/// <summary>The signed payload of a MinuAI commercial license.</summary>
public sealed class LicenseInfo
{
    public int V { get; set; } = 1;
    public string LicenseId { get; set; } = "";
    public string Edition { get; set; } = "commercial";
    public string Customer { get; set; } = "";
    public string Email { get; set; } = "";
    /// <summary>Machine id the license is bound to; empty means any machine.</summary>
    public string Machine { get; set; } = "";
    public DateTimeOffset IssuedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Null means the license never expires.</summary>
    public DateTimeOffset? ExpiresAt { get; set; }
    public List<string> Features { get; set; } = new();
    public int Seats { get; set; } = 1;

    public bool HasFeature(string name)
    {
        foreach (var feature in Features)
        {
            if (feature == "*") return true;
            if (string.Equals(feature, name, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
}

public enum LicenseState
{
    Valid,
    Missing,
    Malformed,
    BadSignature,
    UnsupportedVersion,
    WrongEdition,
    WrongMachine,
    Expired,
    Revoked
}

public sealed record LicenseCheck(LicenseState State, LicenseInfo? Info, string? Detail = null)
{
    public bool Valid => State == LicenseState.Valid;

    public static LicenseCheck Fail(LicenseState state, string? detail = null) =>
        new(state, null, detail);
}
