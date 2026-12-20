namespace MinuAI.Core.Licensing;

/// <summary>
/// The seller's ECDSA P-256 public key (base64 SubjectPublicKeyInfo). The private
/// key never ships; it lives with the seller and is used by MinuAI.LicenseTool.
/// </summary>
public static class LicensePublicKey
{
    public const string Value =
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEakKBNForXHpaUiYxVjGvKVisl5guw3A40KJa7iSQI74inhGWVEW0US14LvszRk7Hnug9YwLpfFVIbjzZnBXMqw==";
}
