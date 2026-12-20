using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;

namespace MinuAI.Desktop;

/// <summary>In-memory dashboard sessions. Nothing is written to disk.</summary>
public sealed class AdminSession
{
    public const string CookieName = "minu_admin";

    private readonly ConcurrentDictionary<string, DateTimeOffset> _tokens = new(StringComparer.Ordinal);

    public string Create(TimeSpan lifetime)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        _tokens[token] = DateTimeOffset.UtcNow.Add(lifetime);
        return token;
    }

    public bool Valid(HttpContext context)
    {
        if (!context.Request.Cookies.TryGetValue(CookieName, out var token)) return false;
        if (!_tokens.TryGetValue(token, out var expires)) return false;
        if (expires <= DateTimeOffset.UtcNow)
        {
            _tokens.TryRemove(token, out _);
            return false;
        }
        return true;
    }

    public void Revoke(HttpContext context)
    {
        if (context.Request.Cookies.TryGetValue(CookieName, out var token))
            _tokens.TryRemove(token, out _);
    }

    public void RevokeAll() => _tokens.Clear();
}
