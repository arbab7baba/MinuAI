using System.Globalization;
using System.Security.Cryptography;
using MinuAI.Core.Licensing;

namespace MinuAI.LicenseTool;

/// <summary>
/// Seller-side tool: create the signing key, issue licenses, and check them.
/// The private key never leaves the seller's machine.
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length == 0) return Usage();
        try
        {
            return args[0].ToLowerInvariant() switch
            {
                "keygen" => Keygen(args),
                "issue" => Issue(args),
                "verify" => Verify(args),
                "machine" => Machine(),
                _ => Usage()
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("error: " + ex.Message);
            return 1;
        }
    }

    private static int Usage()
    {
        Console.WriteLine("""
            MinuAI.LicenseTool

              keygen  --out <folder>                 create private.pem and public.txt
              issue   --key <private.pem> [options]  write a license token
                        --customer "Name"  --email "a@b.c"
                        --machine XXXX-XXXX-XXXX-XXXX   (omit for any machine)
                        --expires 2027-12-31            (omit for perpetual)
                        --features chat,cowork          (default: *)
                        --seats 1  --out license.key
              verify  --license <file> [--public <base64>]
              machine                                print this machine id
            """);
        return 2;
    }

    private static int Keygen(string[] args)
    {
        var outDir = Arg(args, "--out") ?? ".";
        Directory.CreateDirectory(outDir);
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var privatePath = Path.Combine(outDir, "private.pem");
        var publicPath = Path.Combine(outDir, "public.txt");
        if (File.Exists(privatePath))
        {
            Console.Error.WriteLine("refusing to overwrite " + privatePath);
            return 1;
        }
        File.WriteAllText(privatePath, key.ExportPkcs8PrivateKeyPem());
        var publicKey = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        File.WriteAllText(publicPath, publicKey + Environment.NewLine);
        Console.WriteLine("private: " + privatePath);
        Console.WriteLine("public:  " + publicPath);
        Console.WriteLine("PUBLIC-KEY=" + publicKey);
        return 0;
    }

    private static int Issue(string[] args)
    {
        var keyPath = Arg(args, "--key") ?? throw new ArgumentException("--key is required");
        var info = new LicenseInfo
        {
            LicenseId = "lic_" + Guid.NewGuid().ToString("n")[..12],
            Edition = Arg(args, "--edition") ?? "commercial",
            Customer = Arg(args, "--customer") ?? "",
            Email = Arg(args, "--email") ?? "",
            Machine = Arg(args, "--machine") ?? "",
            IssuedAt = DateTimeOffset.UtcNow,
            Seats = int.TryParse(Arg(args, "--seats"), out var seats) ? seats : 1
        };
        if (Arg(args, "--expires") is { } expires)
            info.ExpiresAt = DateTimeOffset.Parse(expires, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
        var features = Arg(args, "--features");
        info.Features = string.IsNullOrWhiteSpace(features)
            ? new List<string> { "*" }
            : features.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();

        using var key = ECDsa.Create();
        key.ImportFromPem(File.ReadAllText(keyPath));
        var token = LicenseToken.Create(info, key);

        var outPath = Arg(args, "--out") ?? "license.key";
        File.WriteAllText(outPath, token + Environment.NewLine);
        Console.WriteLine("license: " + outPath);
        Console.WriteLine("id:      " + info.LicenseId);
        Console.WriteLine("machine: " + (info.Machine.Length > 0 ? info.Machine : "(any)"));
        Console.WriteLine("expires: " + (info.ExpiresAt?.ToString("u") ?? "(never)"));
        Console.WriteLine("TOKEN=" + token);
        return 0;
    }

    private static int Verify(string[] args)
    {
        var path = Arg(args, "--license") ?? throw new ArgumentException("--license is required");
        var publicKey = Arg(args, "--public") ?? LicensePublicKey.Value;
        if (string.IsNullOrWhiteSpace(publicKey))
        {
            Console.Error.WriteLine("no public key: pass --public or embed one in LicensePublicKey");
            return 1;
        }
        var token = File.ReadAllText(path).Trim();
        var check = LicenseVerifier.Verify(token, publicKey, MachineId.Current, DateTimeOffset.UtcNow);
        Console.WriteLine("state:   " + check.State);
        if (check.Detail is { Length: > 0 }) Console.WriteLine("detail:  " + check.Detail);
        if (check.Info is { } info)
        {
            Console.WriteLine("customer:" + info.Customer);
            Console.WriteLine("machine: " + (info.Machine.Length > 0 ? info.Machine : "(any)"));
            Console.WriteLine("expires: " + (info.ExpiresAt?.ToString("u") ?? "(never)"));
        }
        return check.Valid ? 0 : 3;
    }

    private static int Machine()
    {
        Console.WriteLine(MachineId.Current);
        return 0;
    }

    private static string? Arg(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        return null;
    }
}
