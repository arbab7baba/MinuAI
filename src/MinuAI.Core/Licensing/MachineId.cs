using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace MinuAI.Core.Licensing;

/// <summary>
/// A stable, non-identifying fingerprint of this Windows install, printed as
/// <c>XXXX-XXXX-XXXX-XXXX</c>. It is a hash, so it cannot be reversed.
/// </summary>
public static class MachineId
{
    private static string? _cached;

    public static string Current => _cached ??= Compute();

    public static string Compute(string? seed = null)
    {
        var source = seed ?? ReadSeed();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes("minuai|" + source.ToLowerInvariant()));
        var hex = Convert.ToHexString(hash, 0, 8);
        return string.Join('-',
            hex[..4], hex[4..8], hex[8..12], hex[12..16]);
    }

    /// <summary>Two machine ids match when their letters and digits match.</summary>
    public static bool Same(string a, string b) =>
        Normalize(a) == Normalize(b);

    public static string Normalize(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var ch in value)
            if (char.IsLetterOrDigit(ch)) builder.Append(char.ToUpperInvariant(ch));
        return builder.ToString();
    }

    private static string ReadSeed()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Microsoft\Cryptography", writable: false);
            if (key?.GetValue("MachineGuid") is string guid && guid.Length > 0) return guid;
        }
        catch
        {
            // fall through to a weaker but still stable seed
        }
        return Environment.MachineName + "|" + Environment.OSVersion.VersionString;
    }
}
