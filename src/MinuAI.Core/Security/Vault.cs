using System.Security.Cryptography;
using System.Text;

namespace MinuAI.Core.Security;

/// <summary>
/// DPAPI (current user) wrapper for every secret MinuAI stores on disk.
/// Values are prefixed with "dpapi:" so plaintext can never masquerade as sealed.
/// </summary>
public static class Vault
{
    private const string Prefix = "dpapi:";
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("MinuAI.v1");

    public static string Protect(string plaintext)
    {
        if (string.IsNullOrEmpty(plaintext)) return "";
        var bytes = ProtectedData.Protect(
            Encoding.UTF8.GetBytes(plaintext), Entropy, DataProtectionScope.CurrentUser);
        return Prefix + Convert.ToBase64String(bytes);
    }

    public static string Unprotect(string? sealedValue)
    {
        if (string.IsNullOrEmpty(sealedValue) || !sealedValue.StartsWith(Prefix, StringComparison.Ordinal))
            return "";
        try
        {
            var bytes = ProtectedData.Unprotect(
                Convert.FromBase64String(sealedValue[Prefix.Length..]), Entropy,
                DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch
        {
            return "";
        }
    }

    /// <summary>Shows only the first and last few characters of a secret.</summary>
    public static string Mask(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        if (value.Length <= 10) return new string('•', value.Length);
        return value[..4] + new string('•', 6) + value[^4..];
    }
}
