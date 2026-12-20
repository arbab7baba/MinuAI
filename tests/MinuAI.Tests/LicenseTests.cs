using System.Security.Cryptography;
using System.Net;
using System.Net.Sockets;
using System.Text;
using MinuAI.Core;
using MinuAI.Core.Licensing;

namespace MinuAI.Tests;

public class LicenseTests
{
    private static (ECDsa Key, string PublicKey) NewKey()
    {
        var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (key, Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
    }

    private static LicenseInfo Sample(string machine = "") => new()
    {
        LicenseId = "lic_test",
        Edition = "commercial",
        Customer = "Test Customer",
        Machine = machine,
        IssuedAt = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
        ExpiresAt = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero),
        Features = new List<string> { "*" },
        Seats = 1
    };

    [Fact]
    public void Valid_license_is_accepted()
    {
        var (key, publicKey) = NewKey();
        var token = LicenseToken.Create(Sample(), key);
        var check = LicenseVerifier.Verify(token, publicKey, "AAAA-BBBB-CCCC-DDDD",
            new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero));
        Assert.True(check.Valid, check.State + " " + check.Detail);
        Assert.Equal("Test Customer", check.Info!.Customer);
        Assert.True(check.Info.HasFeature("anything"));
    }

    [Fact]
    public void Tampered_payload_fails_the_signature()
    {
        var (key, publicKey) = NewKey();
        var token = LicenseToken.Create(Sample(), key);
        var parts = token.Split('.');
        var payload = LicenseToken.FromBase64Url(parts[1]);
        var text = System.Text.Encoding.UTF8.GetString(payload).Replace("Test Customer", "Other Customer");
        var forged = parts[0] + "." + LicenseToken.Base64Url(System.Text.Encoding.UTF8.GetBytes(text)) + "." + parts[2];
        var check = LicenseVerifier.Verify(forged, publicKey, "AAAA-BBBB-CCCC-DDDD",
            new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero));
        Assert.Equal(LicenseState.BadSignature, check.State);
    }

    [Fact]
    public void Expired_license_is_rejected()
    {
        var (key, publicKey) = NewKey();
        var token = LicenseToken.Create(Sample(), key);
        var check = LicenseVerifier.Verify(token, publicKey, "AAAA-BBBB-CCCC-DDDD",
            new DateTimeOffset(2027, 2, 1, 0, 0, 0, TimeSpan.Zero));
        Assert.Equal(LicenseState.Expired, check.State);
    }

    [Fact]
    public void License_bound_to_another_machine_is_rejected()
    {
        var (key, publicKey) = NewKey();
        var token = LicenseToken.Create(Sample("AAAA-BBBB-CCCC-DDDD"), key);
        var check = LicenseVerifier.Verify(token, publicKey, "1111-2222-3333-4444",
            new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero));
        Assert.Equal(LicenseState.WrongMachine, check.State);
    }

    [Fact]
    public void Machine_binding_ignores_case_and_dashes()
    {
        var (key, publicKey) = NewKey();
        var token = LicenseToken.Create(Sample("aaaa-bbbb-cccc-dddd"), key);
        var check = LicenseVerifier.Verify(token, publicKey, "AAAABBBBCCCCDDDD",
            new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero));
        Assert.True(check.Valid, check.State.ToString());
    }

    [Fact]
    public void Edition_must_match()
    {
        var (key, publicKey) = NewKey();
        var info = Sample();
        info.Edition = "community";
        var token = LicenseToken.Create(info, key);
        var check = LicenseVerifier.Verify(token, publicKey, "AAAA-BBBB-CCCC-DDDD",
            new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero));
        Assert.Equal(LicenseState.WrongEdition, check.State);
    }

    [Fact]
    public void Missing_and_malformed_tokens_are_reported()
    {
        var (_, publicKey) = NewKey();
        var now = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(LicenseState.Missing,
            LicenseVerifier.Verify("", publicKey, "AAAA-BBBB-CCCC-DDDD", now).State);
        Assert.Equal(LicenseState.Malformed,
            LicenseVerifier.Verify("not-a-license", publicKey, "AAAA-BBBB-CCCC-DDDD", now).State);
        Assert.Equal(LicenseState.Malformed,
            LicenseVerifier.Verify("MINUAI1.abc.def", publicKey, "AAAA-BBBB-CCCC-DDDD", now).State);
    }

    [Fact]
    public void Machine_id_is_stable_and_formatted()
    {
        var first = MachineId.Compute("seed-value");
        var second = MachineId.Compute("seed-value");
        Assert.Equal(first, second);
        Assert.Matches("^[0-9A-F]{4}(-[0-9A-F]{4}){3}$", first);
        Assert.NotEqual(first, MachineId.Compute("another-seed"));
        Assert.False(string.IsNullOrWhiteSpace(MachineId.Current));
    }

    [Fact]
    public void Service_stores_and_reloads_a_valid_license()
    {
        var dir = Path.Combine(Path.GetTempPath(), "minuai-license-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        try
        {
            var (key, publicKey) = NewKey();
            var store = new Store(dir);
            var state = store.Load();
            var service = new LicenseService(store, state, publicKey);
            Assert.Equal(LicenseState.Missing, service.Current.State);

            var token = LicenseToken.Create(Sample(MachineId.Current), key);
            var activated = service.Activate(token);
            Assert.True(activated.Valid, activated.State.ToString());
            Assert.True(service.AllowsUse);

            var reloaded = new LicenseService(new Store(dir), new Store(dir).Load(), publicKey);
            Assert.True(reloaded.Current.Valid);

            service.Clear();
            Assert.Equal(LicenseState.Missing, service.Current.State);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void Community_build_does_not_require_a_license()
    {
        var previous = LicensePolicy.Required;
        try
        {
            LicensePolicy.Required = false;
            Assert.Equal("community", LicensePolicy.Edition);
            var dir = Path.Combine(Path.GetTempPath(), "minuai-license-" + Guid.NewGuid().ToString("n"));
            Directory.CreateDirectory(dir);
            var store = new Store(dir);
            var service = new LicenseService(store, store.Load(), "");
            Assert.True(service.AllowsUse);
            Directory.Delete(dir, recursive: true);
        }
        finally
        {
            LicensePolicy.Required = previous;
        }
    }

    [Fact]
    public void License_keys_are_formatted_and_normalized()
    {
        var key = LicenseKeyFormat.NewKey();
        Assert.Matches("^MINU(-[0-9A-Z]{4}){4}$", key);
        var normalized = LicenseKeyFormat.Normalize(key);
        Assert.Equal(16, normalized.Length);
        Assert.Equal(key, LicenseKeyFormat.Format(normalized));
        Assert.Equal(LicenseKeyFormat.Hash(key), LicenseKeyFormat.Hash(key.ToLowerInvariant()));
        Assert.Equal(LicenseKeyFormat.Hash(key),
            LicenseKeyFormat.Hash(key.Replace('-', ' ').ToLowerInvariant()));

        // Crockford-style: I/L read as 1, O as 0.
        Assert.Equal("11110000", LicenseKeyFormat.Normalize("ILil-Oo00"));
        Assert.Equal("AB12", LicenseKeyFormat.Hint("MINU-AB12"));
    }

    [Fact]
    public void Store_creates_finds_and_binds_licenses()
    {
        var dir = Path.Combine(Path.GetTempPath(), "minuai-store-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = new LicenseStore(dir);
            var (record, key) = store.Create("Acme", "a@b.c", seats: 2, expiresAt: null, machine: null);
            Assert.Equal("Acme", record.Customer);
            Assert.NotNull(store.Find(key));
            Assert.Null(store.Find("MINU-0000-0000-0000-0000"));

            Assert.Null(store.BindMachine(record.Id, "AAAA-BBBB-CCCC-DDDD"));
            Assert.Null(store.BindMachine(record.Id, "1111-2222-3333-4444"));
            Assert.Equal("seat_limit", store.BindMachine(record.Id, "9999-8888-7777-6666"));
            Assert.Null(store.BindMachine(record.Id, "aaaabbbbccccdddd"));

            var reloaded = new LicenseStore(dir);
            Assert.Equal(2, reloaded.Find(key)!.Machines.Count);

            Assert.Equal(2, store.ReleaseMachines(record.Id));
            Assert.Empty(store.Find(key)!.Machines);
            Assert.Null(store.BindMachine(record.Id, "9999-8888-7777-6666"));
            Assert.Equal(0, store.ReleaseMachines("lic_missing"));

            Assert.True(store.Revoke(record.Id));
            Assert.True(store.Find(key)!.Revoked);
            Assert.True(store.Revoke(record.Id, revoked: false));
            Assert.False(store.Find(key)!.Revoked);
            Assert.True(store.Delete(record.Id));
            Assert.Null(store.Find(key));
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task Online_activation_reports_a_bad_server_url()
    {
        var dir = Path.Combine(Path.GetTempPath(), "minuai-online-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = new Store(dir);
            var service = new LicenseService(store, store.Load(), "");
            var result = await service.ActivateOnlineAsync("not a url", "MINU-0000", "1.0.0");
            Assert.False(result.Ok);
            Assert.Equal("invalid_server_url", result.Error);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task Server_revocation_sticks_and_restore_clears_it()
    {
        var dir = Path.Combine(Path.GetTempPath(), "minuai-online-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var revoked = true;
        var cts = new CancellationTokenSource();
        var loop = Task.Run(async () =>
        {
            try
            {
                while (!cts.IsCancellationRequested)
                {
                    using var client = await listener.AcceptTcpClientAsync();
                    using var stream = client.GetStream();
                    var buffer = new byte[8192];
                    var total = 0;
                    while (total < buffer.Length)
                    {
                        var read = await stream.ReadAsync(buffer.AsMemory(total));
                        if (read == 0) break;
                        total += read;
                        if (Encoding.ASCII.GetString(buffer, 0, total).Contains("\r\n\r\n")) break;
                    }
                    var body = revoked
                        ? "{\"ok\":false,\"state\":\"revoked\"}"
                        : "{\"ok\":true,\"state\":\"valid\"}";
                    var bytes = Encoding.UTF8.GetBytes(body);
                    var head = "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: "
                        + bytes.Length + "\r\nConnection: close\r\n\r\n";
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
                    await stream.WriteAsync(bytes);
                    await stream.FlushAsync();
                }
            }
            catch
            {
                // listener stopped
            }
        });
        try
        {
            var previousRequired = LicensePolicy.Required;
            LicensePolicy.Required = true;
            try
            {
                var (key, publicKey) = NewKey();
                var store = new Store(dir);
                var state = store.Load();
                var service = new LicenseService(store, state, publicKey);
                var token = LicenseToken.Create(Sample(MachineId.Current), key);
                Assert.True(service.Activate(token).Valid);
                Assert.True(service.AllowsUse);
                state.Settings.LicenseServerUrl = "http://127.0.0.1:" + port;

                var denied = await service.RevalidateAsync("1.0.0");
                Assert.Equal(LicenseState.Revoked, denied.State);
                Assert.False(service.AllowsUse);
                // The local token is still cryptographically valid, but the seller's decision wins.
                Assert.Equal(LicenseState.Revoked, service.Current.State);

                revoked = false;
                var restored = await service.RevalidateAsync("1.0.0");
                Assert.True(restored.Valid, restored.State.ToString());
                Assert.True(service.AllowsUse);
            }
            finally
            {
                LicensePolicy.Required = previousRequired;
            }
        }
        finally
        {
            cts.Cancel();
            listener.Stop();
            try { await loop; } catch { }
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }
}
