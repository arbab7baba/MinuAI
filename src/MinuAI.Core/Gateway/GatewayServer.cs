using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;

namespace MinuAI.Core.Gateway;

/// <summary>Hosts the local Kestrel server on the loopback interface only.</summary>
public sealed class GatewayServer : IAsyncDisposable
{
    private WebApplication? _app;

    public int Port { get; private set; }
    public bool Running => _app is not null;

    public async Task<bool> TryStartAsync(int port, Action<WebApplication> configure)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, port));
        var app = builder.Build();
        configure(app);
        try
        {
            await app.StartAsync();
        }
        catch
        {
            await app.DisposeAsync();
            return false;
        }
        _app = app;
        Port = port;
        return true;
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is null) return;
        await _app.StopAsync();
        await _app.DisposeAsync();
        _app = null;
    }
}
