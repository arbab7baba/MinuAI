using System.Diagnostics;
using MinuAI.Agent;

namespace MinuAI.Tests;

public sealed class GitTests
{
    [Fact]
    public void BranchNameValidation_BlocksUnsafeInputs()
    {
        Assert.True(GitStatus.IsValidBranchName("main"));
        Assert.True(GitStatus.IsValidBranchName("feature/git-ops"));
        Assert.True(GitStatus.IsValidBranchName("release-1.0"));

        Assert.False(GitStatus.IsValidBranchName(""));
        Assert.False(GitStatus.IsValidBranchName("-f"));
        Assert.False(GitStatus.IsValidBranchName("a b"));
        Assert.False(GitStatus.IsValidBranchName("bad..name"));
        Assert.False(GitStatus.IsValidBranchName("ref@{0}"));
        Assert.False(GitStatus.IsValidBranchName("branch.lock"));
        Assert.False(GitStatus.IsValidBranchName("a\\b"));
    }

    [Fact]
    public void RelativePathValidation_BlocksTraversalAndFlags()
    {
        Assert.True(GitStatus.IsSafeRelativePath("README.md"));
        Assert.True(GitStatus.IsSafeRelativePath("src/app.cs"));

        Assert.False(GitStatus.IsSafeRelativePath(""));
        Assert.False(GitStatus.IsSafeRelativePath("-u"));
        Assert.False(GitStatus.IsSafeRelativePath("../secret.txt"));
        Assert.False(GitStatus.IsSafeRelativePath("src/../../secret.txt"));
        Assert.False(GitStatus.IsSafeRelativePath(@"C:\Windows\System32\cmd.exe"));
    }

    [Fact]
    public void Parse_ExtractsBranchAndEntries()
    {
        var sample = "## main...origin/main\n M src/a.cs\n?? new.txt\nR  old.cs -> renamed.cs\n";
        var (branch, entries) = GitStatus.Parse(sample);

        Assert.Equal("main", branch);
        Assert.Equal(3, entries.Count);
        Assert.Equal("M", entries[0].Code);
        Assert.Equal("src/a.cs", entries[0].Path);
        Assert.Equal("??", entries[1].Code);
        Assert.Equal("new.txt", entries[1].Path);
        Assert.Equal("R", entries[2].Code);
        Assert.Equal("renamed.cs", entries[2].Path);
    }

    [Fact]
    public async Task RealRepository_DiffBranchRestoreAndCommitWork()
    {
        var root = Path.Combine(Path.GetTempPath(), "minuai-git-test-" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(root);
        try
        {
            var probe = await RunGit(root, "init");
            if (probe != 0) return; // skip cleanly only if git itself is unavailable

            await RunGit(root, "config", "user.email", "test@minuai.local");
            await RunGit(root, "config", "user.name", "MinuAI Test");

            var file = Path.Combine(root, "hello.txt");
            await File.WriteAllTextAsync(file, "first line\n");

            var commit1 = await GitStatus.CommitAsync(
                root, "initial commit", new[] { "hello.txt" }, stageAll: false, CancellationToken.None);
            Assert.True(commit1.Ok, commit1.Error);

            // Modify and verify real diff
            await File.WriteAllTextAsync(file, "first line\nsecond line\n");
            var diff = await GitStatus.DiffAsync(root, "hello.txt", staged: false, CancellationToken.None);
            Assert.True(diff.Ok, diff.Error);
            Assert.Contains("+second line", diff.Output);

            // Restore and verify working file matches committed bytes
            var restore = await GitStatus.RestoreAsync(root, "hello.txt", CancellationToken.None);
            Assert.True(restore.Ok, restore.Error);
            Assert.Equal("first line\n", (await File.ReadAllTextAsync(file)).Replace("\r\n", "\n"));

            // Create and checkout a new branch
            var checkout = await GitStatus.CheckoutAsync(root, "feature/test-branch", create: true, CancellationToken.None);
            Assert.True(checkout.Ok, checkout.Error);

            var (available, branches, err) = await GitStatus.BranchesAsync(root, CancellationToken.None);
            Assert.True(available);
            Assert.Equal("", err);
            Assert.Contains(branches, b => b.Name == "feature/test-branch" && b.Current);

            // Commit a new change on the branch
            await File.WriteAllTextAsync(file, "updated on branch\n");
            var commit2 = await GitStatus.CommitAsync(
                root, "update on branch", paths: null, stageAll: true, CancellationToken.None);
            Assert.True(commit2.Ok, commit2.Error);

            var (_, activeBranch, entries, statusErr) = await GitStatus.ReadAsync(root, CancellationToken.None);
            Assert.Equal("", statusErr);
            Assert.Equal("feature/test-branch", activeBranch);
            Assert.Empty(entries);
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch { }
        }
    }

    private static async Task<int> RunGit(string root, params string[] args)
    {
        var start = new ProcessStartInfo("git", "")
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var a in args) start.ArgumentList.Add(a);
        try
        {
            using var p = Process.Start(start);
            if (p is null) return -1;
            await p.WaitForExitAsync();
            return p.ExitCode;
        }
        catch
        {
            return -1;
        }
    }
}
