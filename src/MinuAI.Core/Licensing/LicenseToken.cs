using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MinuAI.Core.Licensing;

/// <summary>
/// The text form of a license: <c>MINUAI1.&lt;payload&gt;.&lt;signature&gt;</c>.
/// Payload and signature are base64url without padding. The signature covers the
/// literal ASCII of <c>MINUAI1.&lt;payload&gt;</c>.
/// </summary>
public static class LicenseToken
{
    public const string Header = "MINUAI1";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    public static string Create(LicenseInfo info, ECDsa privateKey)
    {
        var payload = Base64Url(JsonSerializer.SerializeToUtf8Bytes(info, Json));
        var signed = Encoding.ASCII.GetBytes(Header + "." + payload);
        var signature = privateKey.SignData(
            signed, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return Header + "." + payload + "." + Base64Url(signature);
    }

    public static bool TryParse(string? token, out LicenseInfo? info, out byte[] signature, out string signedText)
    {
        info = null;
        signature = Array.Empty<byte>();
        signedText = "";
        if (string.IsNullOrWhiteSpace(token)) return false;

        var parts = token.Trim().Split('.');
        if (parts.Length != 3) return false;
        if (!string.Equals(parts[0], Header, StringComparison.Ordinal)) return false;

        try
        {
            var payloadBytes = FromBase64Url(parts[1]);
            signature = FromBase64Url(parts[2]);
            info = JsonSerializer.Deserialize<LicenseInfo>(payloadBytes, Json);
            signedText = Header + "." + parts[1];
            return info is not null;
        }
        catch
        {
            info = null;
            return false;
        }
    }

    public static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] FromBase64Url(string text)
    {
        var padded = text.Replace('-', '+').Replace('_', '/');
        switch (padded.Length % 4)
        {
            case 2: padded += "=="; break;
            case 3: padded += "="; break;
        }
        return Convert.FromBase64String(padded);
    }
}
