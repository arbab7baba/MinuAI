using MinuAI.Core;

namespace MinuAI.Tests;

public sealed class StoreTests
{
    private static string TempDir() =>
        Path.Combine(Path.GetTempPath(), "minu-store-" + Guid.NewGuid().ToString("n"));

    [Fact]
    public void SavesAndLoadsState()
    {
        var dir = TempDir();
        try
        {
            var store = new Store(dir);
            var state = new AppState();
            state.Providers.Add(new Provider { Name = "Test", BaseUrl = "https://example.test/v1" });
            state.Settings.Language = "en";
            store.Save(state);

            Assert.True(File.Exists(store.StatePath));
            Assert.False(File.Exists(store.StatePath + ".tmp"));

            var loaded = store.Load();
            Assert.Single(loaded.Providers);
            Assert.Equal("Test", loaded.Providers[0].Name);
            Assert.Equal("en", loaded.Settings.Language);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void MissingFileReturnsEmptyState()
    {
        var dir = TempDir();
        try
        {
            var state = new Store(dir).Load();
            Assert.Empty(state.Providers);
            Assert.Equal(20130, state.Settings.Port);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void CorruptFileIsKeptAside()
    {
        var dir = TempDir();
        try
        {
            var store = new Store(dir);
            File.WriteAllText(store.StatePath, "{ not json");
            var state = store.Load();
            Assert.Empty(state.Providers);
            Assert.False(File.Exists(store.StatePath));
            Assert.Single(Directory.GetFiles(dir, "state.corrupt-*.json"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void LogAppendsLines()
    {
        var dir = TempDir();
        try
        {
            var store = new Store(dir);
            store.Log("first");
            store.Log("second");
            var text = File.ReadAllText(store.LogPath);
            Assert.Contains("first", text);
            Assert.Contains("second", text);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
