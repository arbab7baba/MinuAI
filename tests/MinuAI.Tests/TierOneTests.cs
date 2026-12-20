using System.Text.Json.Nodes;
using MinuAI.Agent;

namespace MinuAI.Tests;

public sealed class TierOneTests : IDisposable
{
    private readonly string _root;
    private readonly string _workspace;

    public TierOneTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "minuai-tier1-" + Guid.NewGuid().ToString("n")[..8]);
        _workspace = Path.Combine(_root, "ws");
        Directory.CreateDirectory(_workspace);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void DiffShowsTheChangedLineWithContext()
    {
        var diff = UnifiedDiff.Create("notes.md", "a\nb\nc\n", "a\nB\nc\n");
        Assert.Contains("--- a/notes.md", diff);
        Assert.Contains("+++ b/notes.md", diff);
        Assert.Contains("-b", diff);
        Assert.Contains("+B", diff);
        Assert.Contains(" a", diff);
    }

    [Fact]
    public void DiffIsEmptyForIdenticalText()
    {
        Assert.Equal("", UnifiedDiff.Create("x.txt", "same\n", "same\n"));
    }

    [Fact]
    public void RevertingACreatedFileDeletesIt()
    {
        var store = new CheckpointStore(_root);
        var file = Path.Combine(_workspace, "new.txt");
        File.WriteAllText(file, "hello");
        var entry = store.Record("run1", "task1", _workspace, file, "new.txt", null, "hello");

        Assert.True(entry.Created);
        Assert.Equal("new.txt", entry.Path);
        Assert.Contains("+hello", entry.Diff);
        Assert.Equal(1, entry.Added);
        Assert.Single(store.List("run1"));

        var (ok, error) = store.Revert(entry.Id);
        Assert.True(ok, error);
        Assert.False(File.Exists(file));
        Assert.True(store.Get(entry.Id)!.Reverted);
    }

    [Fact]
    public void RevertingAModifiedFileRestoresTheOldBytes()
    {
        var store = new CheckpointStore(_root);
        var file = Path.Combine(_workspace, "keep.txt");
        File.WriteAllText(file, "old");
        var entry = store.Record("run1", "task1", _workspace, file, "keep.txt",
            System.Text.Encoding.UTF8.GetBytes("old"), "new");

        File.WriteAllText(file, "new");
        var (ok, error) = store.Revert(entry.Id);
        Assert.True(ok, error);
        Assert.Equal("old", File.ReadAllText(file));
        Assert.Equal(1, entry.Removed);
        Assert.Equal(1, entry.Added);
    }

    [Fact]
    public void RevertRefusesAPathOutsideTheWorkspace()
    {
        var store = new CheckpointStore(_root);
        var outside = Path.Combine(_root, "outside.txt");
        File.WriteAllText(outside, "x");
        var entry = store.Record("run1", "", _workspace, outside, "../outside.txt", null, "x");
        var (ok, error) = store.Revert(entry.Id);
        Assert.False(ok);
        Assert.Equal("outside_workspace", error);
        Assert.True(File.Exists(outside));
    }

    [Fact]
    public async Task WorkspaceWriteRecordsACheckpoint()
    {
        var store = new CheckpointStore(_root);
        var workspace = new Workspace(_workspace);
        var tools = new WorkspaceTools(workspace, Path.Combine(_root, "actions.log"))
        {
            Checkpoints = store,
            RunId = "run9",
            TaskId = "task9"
        };

        var outcome = await tools.RunAsync("fs.write",
            new JsonObject { ["path"] = "a.txt", ["content"] = "one\ntwo\n" }, CancellationToken.None);
        Assert.True(outcome.Ok, outcome.Text);

        var list = store.List("run9");
        Assert.Single(list);
        Assert.Equal("a.txt", list[0].Path);
        Assert.True(list[0].Created);
        Assert.Equal("task9", list[0].TaskId);
    }

    [Fact]
    public void ParsesGitPorcelainOutput()
    {
        var text = "## main...origin/main [ahead 1]\n M src/app.js\n?? notes.md\nR  old.txt -> new.txt\n";
        var (branch, entries) = GitStatus.Parse(text);
        Assert.Equal("main", branch);
        Assert.Equal(3, entries.Count);
        Assert.Equal("M", entries[0].Code);
        Assert.Equal("src/app.js", entries[0].Path);
        Assert.Equal("??", entries[1].Code);
        Assert.Equal("new.txt", entries[2].Path);
    }

    [Fact]
    public async Task ShellRunnerReturnsRealOutput()
    {
        var (ok, text) = await ShellRunner.RunAsync(_workspace, "echo minu-ok", CancellationToken.None);
        Assert.True(ok, text);
        Assert.Contains("minu-ok", text);
    }
}
