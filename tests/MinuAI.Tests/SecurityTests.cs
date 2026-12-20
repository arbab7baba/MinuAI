using MinuAI.Core;
using MinuAI.Core.Security;

namespace MinuAI.Tests;

public sealed class VaultTests
{
    [Fact]
    public void RoundTripsASecret()
    {
        var sealedValue = Vault.Protect("sk-secret-value");
        Assert.StartsWith("dpapi:", sealedValue);
        Assert.DoesNotContain("sk-secret-value", sealedValue);
        Assert.Equal("sk-secret-value", Vault.Unprotect(sealedValue));
    }

    [Fact]
    public void EmptyAndPlaintextProduceNothing()
    {
        Assert.Equal("", Vault.Protect(""));
        Assert.Equal("", Vault.Unprotect(""));
        Assert.Equal("", Vault.Unprotect("plain-text"));
        Assert.Equal("", Vault.Unprotect("dpapi:not-base64"));
    }

    [Fact]
    public void MasksSecrets()
    {
        Assert.Equal("", Vault.Mask(""));
        Assert.Equal("sk-1••••••abcd", Vault.Mask("sk-12345678abcd"));
        Assert.Equal("•••", Vault.Mask("abc"));
    }
}

public sealed class PasswordHashTests
{
    [Fact]
    public void VerifiesTheRightPasswordOnly()
    {
        var record = PasswordHash.Create("correct horse", iterations: 10_000);
        Assert.True(PasswordHash.Verify("correct horse", record));
        Assert.False(PasswordHash.Verify("wrong horse", record));
    }

    [Fact]
    public void UsesAUniqueSalt()
    {
        var first = PasswordHash.Create("same password", iterations: 10_000);
        var second = PasswordHash.Create("same password", iterations: 10_000);
        Assert.NotEqual(first.Salt, second.Salt);
        Assert.NotEqual(first.Hash, second.Hash);
    }

    [Fact]
    public void RejectsBrokenRecords()
    {
        Assert.False(PasswordHash.Verify("x", new PasswordRecord()));
        Assert.False(PasswordHash.Verify("x", new PasswordRecord { Salt = "!!", Hash = "!!" }));
    }
}

public sealed class ClientKeyTests
{
    [Fact]
    public void GeneratesMatchingKeys()
    {
        var key = ClientKeyAuth.Generate();
        Assert.StartsWith("minu_", key);
        var hash = ClientKeyAuth.Hash(key);
        Assert.True(ClientKeyAuth.Matches(key, hash));
        Assert.False(ClientKeyAuth.Matches(key + "x", hash));
        Assert.False(ClientKeyAuth.Matches("", hash));
        Assert.False(ClientKeyAuth.Matches(key, ""));
    }

    [Fact]
    public void PrefixIsShortAndStable()
    {
        var key = ClientKeyAuth.Generate();
        var prefix = ClientKeyAuth.PrefixOf(key);
        Assert.StartsWith("minu_", prefix);
        Assert.True(prefix.Length < key.Length);
        Assert.Equal(prefix, ClientKeyAuth.PrefixOf(key));
    }
}
