namespace MinuAI.Core.Licensing;

/// <summary>
/// Whether this build insists on a license. The commercial installer turns it
/// on; the community build leaves it off, so the same code serves both.
/// </summary>
public static class LicensePolicy
{
    public static bool Required { get; set; }

    /// <summary>"commercial" or "community".</summary>
    public static string Edition => Required ? "commercial" : "community";
}
