using System.Diagnostics;
using System.IO.Compression;
using Microsoft.Win32;

namespace MinuAI.Setup;

/// <summary>Copies the embedded payload, wires up shortcuts and the uninstall entry.</summary>
internal static class Installer
{
    public const string AppName = "MinuAI";
    public const string Version = "1.0.0";
    private const string UninstallKey =
        @"Software\Microsoft\Windows\CurrentVersion\Uninstall\MinuAI";

    public static string DefaultDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Programs", "MinuAI");

    public static string ExePath(string dir) => Path.Combine(dir, "MinuAI.exe");

    public static Stream? OpenPayload() =>
        typeof(Installer).Assembly.GetManifestResourceStream("payload.zip");

    /// <summary>True when the embedded zip really contains the application.</summary>
    public static bool HasRealPayload()
    {
        try
        {
            using var stream = OpenPayload();
            if (stream is null) return false;
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
            return zip.Entries.Any(e =>
                string.Equals(e.FullName, "MinuAI.exe", StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return false;
        }
    }

    public static async Task InstallAsync(
        string dir, IProgress<string>? status, IProgress<int>? progress, CancellationToken ct)
    {
        status?.Report("Stopping a running MinuAI…");
        StopRunning();

        status?.Report("Creating " + dir);
        Directory.CreateDirectory(dir);
        CleanPreviousInstall(dir);

        using var stream = OpenPayload()
            ?? throw new InvalidOperationException("The installer has no payload.");
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var entries = zip.Entries.Where(e => e.Name.Length > 0).ToList();
        if (entries.Count == 0) throw new InvalidOperationException("The payload is empty.");

        var root = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        var done = 0;
        foreach (var entry in entries)
        {
            ct.ThrowIfCancellationRequested();
            var target = Path.GetFullPath(Path.Combine(root, entry.FullName));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
            progress?.Report((int)(100.0 * (++done) / entries.Count));
            if (done % 5 == 0) await Task.Yield();
        }

        status?.Report("Creating shortcuts…");
        CreateShortcuts(dir);
        status?.Report("Registering the uninstaller…");
        WriteUninstallEntry(dir);
        await Task.CompletedTask;
    }

    /// <summary>
    /// Removes files from an earlier install so an upgrade never leaves stale
    /// binaries behind. Only a folder that already holds MinuAI is touched.
    /// </summary>
    private static void CleanPreviousInstall(string dir)
    {
        try
        {
            var full = Path.GetFullPath(dir);
            if (!Directory.Exists(full)) return;
            var entries = Directory.EnumerateFileSystemEntries(full).ToList();
            if (entries.Count == 0) return;
            var looksLikeInstall = File.Exists(Path.Combine(full, "MinuAI.exe")) ||
                                   File.Exists(Path.Combine(full, "Uninstall.exe"));
            if (!looksLikeInstall) return;
            foreach (var entry in entries)
            {
                try
                {
                    if (Directory.Exists(entry)) Directory.Delete(entry, recursive: true);
                    else File.Delete(entry);
                }
                catch
                {
                    // a locked file is overwritten by the payload below
                }
            }
        }
        catch
        {
            // an unreadable folder still gets the new files written over it
        }
    }

    public static void Uninstall(string? dir = null)
    {
        StopRunning();
        dir ??= DefaultDir;
        foreach (var shortcut in ShortcutPaths())
        {
            try { if (File.Exists(shortcut)) File.Delete(shortcut); } catch { }
        }
        try { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false); }
        catch { }

        // The uninstaller lives inside the folder it must delete, so let cmd do it
        // a moment after this process exits.
        try
        {
            var quoted = "\"" + dir + "\"";
            Process.Start(new ProcessStartInfo("cmd.exe",
                "/c ping -n 3 127.0.0.1 >nul & rmdir /s /q " + quoted +
                " & if exist " + quoted + " (ping -n 3 127.0.0.1 >nul & rmdir /s /q " + quoted + ")")
            {
                CreateNoWindow = true,
                UseShellExecute = false
            });
        }
        catch
        {
            // nothing else we can do
        }
    }

    public static void Launch(string dir)
    {
        try
        {
            Process.Start(new ProcessStartInfo(ExePath(dir)) { WorkingDirectory = dir });
        }
        catch
        {
            // the user can start it from the shortcut
        }
    }

    private static void StopRunning()
    {
        foreach (var process in Process.GetProcessesByName("MinuAI"))
        {
            try
            {
                process.Kill();
                process.WaitForExit(5000);
            }
            catch
            {
                // it may have exited already
            }
        }
    }

    private static IEnumerable<string> ShortcutPaths()
    {
        yield return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop), AppName + ".lnk");
        yield return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk");
    }

    private static void CreateShortcuts(string dir)
    {
        var exe = ExePath(dir);
        if (!File.Exists(exe)) throw new InvalidOperationException("MinuAI.exe was not installed.");

        var shellType = Type.GetTypeFromProgID("WScript.Shell")
            ?? throw new InvalidOperationException("WScript.Shell is unavailable.");
        dynamic shell = Activator.CreateInstance(shellType)!;
        foreach (var path in ShortcutPaths())
        {
            try
            {
                dynamic link = shell.CreateShortcut(path);
                link.TargetPath = exe;
                link.WorkingDirectory = dir;
                link.IconLocation = exe + ",0";
                link.Description = "MinuAI Pro — one app for every model, tool and task";
                link.Save();
            }
            catch
            {
                // a missing Start menu folder must not fail the install
            }
        }
    }

    private static void WriteUninstallEntry(string dir)
    {
        var exe = ExePath(dir);
        var uninstaller = Path.Combine(dir, "Uninstall.exe");
        var extracted = ExtractUninstaller(uninstaller);

        var command = extracted
            ? "\"" + uninstaller + "\" --uninstall --dir \"" + dir + "\""
            : "\"" + (Environment.ProcessPath ?? exe) + "\" --uninstall --dir \"" + dir + "\"";

        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey, writable: true);
        key.SetValue("DisplayName", "MinuAI Pro");
        key.SetValue("DisplayVersion", Version);
        key.SetValue("Publisher", "MinuAI Pro");
        key.SetValue("DisplayIcon", exe + ",0");
        key.SetValue("InstallLocation", dir);
        key.SetValue("UninstallString", command);
        key.SetValue("QuietUninstallString", command);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("EstimatedSize", DirectorySizeKb(dir), RegistryValueKind.DWord);
    }

    /// <summary>Writes the small dedicated uninstaller next to the app.</summary>
    private static bool ExtractUninstaller(string target)
    {
        try
        {
            using var stream = typeof(Installer).Assembly
                .GetManifestResourceStream("uninstall.exe");
            if (stream is null) return false;
            using var file = File.Create(target);
            stream.CopyTo(file);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static int DirectorySizeKb(string dir)
    {
        try
        {
            var bytes = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
                .Sum(file => new FileInfo(file).Length);
            return (int)Math.Min(int.MaxValue, bytes / 1024);
        }
        catch
        {
            return 0;
        }
    }
}
