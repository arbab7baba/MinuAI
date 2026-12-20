using System.Security.Cryptography;
using System.Text;

namespace MinuAI.Core.Licensing;

/// <summary>Checks a license token against a public key, a machine id and the clock.</summary>
public static class LicenseVerifier
{
    public static LicenseCheck Verify(
        string? token,
        string publicKeyBase64,
        string machineId,
        DateTimeOffset now,
        string requiredEdition = "commercial")
    {
        if (string.IsNullOrWhiteSpace(token)) return LicenseCheck.Fail(LicenseState.Missing);

        if (!LicenseToken.TryParse(token, out var info, out var signature, out var signedText))
            return LicenseCheck.Fail(LicenseState.Malformed);
        if (info is null) return LicenseCheck.Fail(LicenseState.Malformed);
        if (info.V != 1) return LicenseCheck.Fail(LicenseState.UnsupportedVersion, "v=" + info.V);

        try
        {
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKeyBase64), out _);
            var ok = key.VerifyData(
                Encoding.ASCII.GetBytes(signedText), signature,
                HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
            if (!ok) return LicenseCheck.Fail(LicenseState.BadSignature);
        }
        catch (Exception ex)
        {
            return LicenseCheck.Fail(LicenseState.BadSignature, ex.GetType().Name);
        }

        if (!string.Equals(info.Edition, requiredEdition, StringComparison.OrdinalIgnoreCase))
            return LicenseCheck.Fail(LicenseState.WrongEdition, info.Edition);

        if (!string.IsNullOrWhiteSpace(info.Machine) &&
            !MachineId.Same(info.Machine, machineId))
            return LicenseCheck.Fail(LicenseState.WrongMachine);

        if (info.ExpiresAt is { } expires && expires <= now)
            return LicenseCheck.Fail(LicenseState.Expired, expires.ToString("u"));

        return new LicenseCheck(LicenseState.Valid, info);
    }
}
