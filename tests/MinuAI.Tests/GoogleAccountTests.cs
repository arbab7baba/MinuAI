using MinuAI.Core.Security;

namespace MinuAI.Tests;

public sealed class GoogleAccountTests
{
    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "minuai-google-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void SupportsMultipleAccounts_SwitchingAndRemoval_WithDpapiSealing()
    {
        var dir = TempDir();
        try
        {
            var store = new GoogleAccountStore(dir);
            var first = store.Upsert(
                "sub_1", "one@gmail.com", "User One", "", "secret_access_1", "secret_refresh_1", 3600);
            var second = store.Upsert(
                "sub_2", "two@gmail.com", "User Two", "", "secret_access_2", "secret_refresh_2", 3600);

            Assert.Equal(2, store.List().Count);
            Assert.Equal(second.Id, store.Active()?.Id);

            Assert.True(store.SwitchTo(first.Id));
            Assert.Equal("one@gmail.com", store.Active()?.Email);

            var diskJson = File.ReadAllText(Path.Combine(dir, "google-accounts.json"));
            Assert.DoesNotContain("secret_access_1", diskJson);
            Assert.DoesNotContain("secret_refresh_1", diskJson);
            Assert.DoesNotContain("secret_access_2", diskJson);
            Assert.Contains("dpapi:", diskJson);

            Assert.True(store.Remove(first.Id));
            Assert.Single(store.List());
            Assert.Equal("two@gmail.com", store.Active()?.Email);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void PkceChallenge_IsDistinctFromVerifier()
    {
        var (verifier, challenge) = GoogleAccountStore.GeneratePkce();
        Assert.NotEmpty(verifier);
        Assert.NotEmpty(challenge);
        Assert.NotEqual(verifier, challenge);
    }
}
