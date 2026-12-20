using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using MinuAI.Tools.Updates;

namespace MinuAI.Tests;

public sealed class UpdateTests
{
    [Fact]
    public async Task VerifiesASignedManifestAndDownloadsTheExactFile()
    {
        using var rsa = RSA.Create(2048);
        var publicKey = Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo());
        var fileBytes = Encoding.UTF8.GetBytes("installer-bytes");
        var sha = Convert.ToHexString(SHA256.HashData(fileBytes)).ToLowerInvariant();
        using var server = new StubUpdateServer(fileBytes);

        const string version = "1.2.0";
        var payload = UpdateService.Payload(version, server.FileUrl, sha);
        var signature = Convert.ToBase64String(rsa.SignData(
            Encoding.UTF8.GetBytes(payload), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        server.Manifest = new JsonObject
        {
            ["version"] = version,
            ["url"] = server.FileUrl,
            ["sha256"] = sha,
            ["signature"] = signature
        }.ToJsonString();

        var service = new UpdateService();
        var check = await service.CheckAsync(server.ManifestUrl, publicKey, "1.0.0",
            CancellationToken.None);
        Assert.True(check.Ok, check.Error);
        Assert.True(check.Available);
        Assert.Equal(version, check.Version);

        var download = await service.DownloadAsync(check.Url, check.Sha256, CancellationToken.None);
        Assert.True(download.Ok, download.Error);
        Assert.Equal(fileBytes, await File.ReadAllBytesAsync(download.Path));
        File.Delete(download.Path);
    }

    [Fact]
    public async Task RejectsATamperedManifest()
    {
        using var rsa = RSA.Create(2048);
        var publicKey = Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo());
        using var server = new StubUpdateServer(Encoding.UTF8.GetBytes("x"));
        var sha = new string('a', 64);
        var signature = Convert.ToBase64String(rsa.SignData(
            Encoding.UTF8.GetBytes(UpdateService.Payload("1.0.0", server.FileUrl, sha)),
            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        server.Manifest = new JsonObject
        {
            ["version"] = "9.9.9",
            ["url"] = server.FileUrl,
            ["sha256"] = sha,
            ["signature"] = signature
        }.ToJsonString();

        var check = await new UpdateService().CheckAsync(server.ManifestUrl, publicKey,
            "1.0.0", CancellationToken.None);
        Assert.False(check.Ok);
        Assert.Equal("update_signature_invalid", check.Error);
    }

    private sealed class StubUpdateServer : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _loop;
        private readonly byte[] _file;

        public string ManifestUrl { get; }
        public string FileUrl { get; }
        public string Manifest { get; set; } = "{}";

        public StubUpdateServer(byte[] file)
        {
            _file = file;
            var port = FreePort();
            var root = $"http://127.0.0.1:{port}/";
            ManifestUrl = root + "manifest.json";
            FileUrl = root + "setup.exe";
            _listener.Prefixes.Add(root);
            _listener.Start();
            _loop = Task.Run(LoopAsync);
        }

        private static int FreePort()
        {
            var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        private async Task LoopAsync()
        {
            while (!_cts.IsCancellationRequested)
            {
                HttpListenerContext ctx;
                try { ctx = await _listener.GetContextAsync(); }
                catch { return; }
                _ = Task.Run(async () =>
                {
                    if (ctx.Request.Url!.AbsolutePath.EndsWith("manifest.json"))
                    {
                        ctx.Response.ContentType = "application/json";
                        var bytes = Encoding.UTF8.GetBytes(Manifest);
                        await ctx.Response.OutputStream.WriteAsync(bytes);
                    }
                    else
                    {
                        ctx.Response.ContentType = "application/octet-stream";
                        await ctx.Response.OutputStream.WriteAsync(_file);
                    }
                    ctx.Response.Close();
                });
            }
        }

        public void Dispose()
        {
            _cts.Cancel();
            try { _listener.Stop(); } catch { }
            try { _loop.Wait(2000); } catch { }
        }
    }
}
