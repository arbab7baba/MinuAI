using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using MinuAI.Tools.Marketplace;
using MinuAI.Tools.Skills;

namespace MinuAI.Tests;

public sealed class MarketplaceTests
{
    [Fact]
    public async Task ListsAndInstallsASkillFromTheIndex()
    {
        using var server = new StubIndexServer("""
            {"skills":[
              {"id":"review","name":"Code review","description":"Reviews a diff","instructions":"Read the diff and list risks."},
              {"id":"","name":"broken","instructions":"x"}
            ]}
            """);
        var service = new MarketplaceService();
        var index = await service.IndexAsync(server.Url, "", CancellationToken.None);
        Assert.True(index.Ok, index.Error);
        var entry = Assert.Single(index.Skills);
        Assert.Equal("review", entry.Id);

        var dir = Path.Combine(Path.GetTempPath(), "minu-market-" + Guid.NewGuid().ToString("n")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var store = new SkillStore(dir);
            var install = await service.InstallAsync(server.Url, "", "review", store,
                CancellationToken.None);
            Assert.True(install.Ok, install.Error);
            var skill = Assert.Single(store.All());
            Assert.Equal("Code review", skill.Name);
            Assert.Contains("list risks", store.ReadInstructions(skill.Id));

            var missing = await service.InstallAsync(server.Url, "", "nope", store,
                CancellationToken.None);
            Assert.False(missing.Ok);
            Assert.Equal("marketplace_skill_not_found", missing.Error);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task RejectsAnUnsignedOrTamperedIndexWhenAKeyIsSet()
    {
        using var rsa = RSA.Create(2048);
        var publicKey = Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo());
        var skills = new List<MarketplaceSkill>
        {
            new("review", "Code review", "Reviews a diff", "Read the diff and list risks.")
        };
        var signature = Convert.ToBase64String(rsa.SignData(
            Encoding.UTF8.GetBytes(MarketplaceService.Canonical(skills)),
            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        var json = new JsonObject
        {
            ["skills"] = new JsonArray(new JsonObject
            {
                ["id"] = "review",
                ["name"] = "Code review",
                ["description"] = "Reviews a diff",
                ["instructions"] = "Read the diff and list risks."
            }),
            ["signature"] = signature
        }.ToJsonString();

        using var server = new StubIndexServer(json);
        var service = new MarketplaceService();
        var ok = await service.IndexAsync(server.Url, publicKey, CancellationToken.None);
        Assert.True(ok.Ok, ok.Error);

        using var other = RSA.Create(2048);
        var wrongKey = Convert.ToBase64String(other.ExportSubjectPublicKeyInfo());
        var bad = await service.IndexAsync(server.Url, wrongKey, CancellationToken.None);
        Assert.False(bad.Ok);
        Assert.Equal("marketplace_signature_invalid", bad.Error);
    }

    private sealed class StubIndexServer : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _loop;
        private readonly string _json;

        public string Url { get; }

        public StubIndexServer(string json)
        {
            _json = json;
            var port = FreePort();
            Url = $"http://127.0.0.1:{port}/index.json";
            _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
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
                    ctx.Response.ContentType = "application/json";
                    await ctx.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(_json));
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
