using System.Security.Cryptography;
using System.Text;

namespace MinuAI.Core.Security;

/// <summary>Generates and checks local gateway keys ("minu_...").</summary>
public static class ClientKeyAuth
{
    private const string Prefix = "minu_";

    public static string Generate() =>
        Prefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();

    public static string Hash(string key) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();

    public static string PrefixOf(string key) =>
        key.Length <= Prefix.Length + 6 ? key : key[..(Prefix.Length + 6)];

    public static bool Matches(string? key, string? storedHash)
    {
        if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(storedHash)) return false;
        var actual = Encoding.UTF8.GetBytes(Hash(key));
        var expected = Encoding.UTF8.GetBytes(storedHash);
        return actual.Length == expected.Length &&
               CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}
