using System.Diagnostics;
using Microsoft.Win32;

namespace MinuAI.Uninstall;

/// <summary>
/// Standalone uninstaller. It always uninstalls, no matter how it is started:
/// double-clicked, called from "Apps &amp; features", or run with --uninstall.
/// </summary>
internal static class Program
{
    private const string AppName = "MinuAI";
    private const string UninstallKey =
        @"Software\Microsoft\Windows\CurrentVersion\Uninstall\MinuAI";

    private static int Main(string[] args)
    {
        var dir = Arg(args, "--dir") ?? AppContext.BaseDirectory.TrimEnd(
            Path.DirectorySeparatorChar);
        var quiet = args.Any(a => a.Equals("--quiet", StringComparison.OrdinalIgnoreCase));

        StopRunning();

        foreach (var shortcut in ShortcutPaths())
        {
            try
            {
                if (File.Exists(shortcut)) File.Delete(shortcut);
            }
            catch
            {
                // a locked shortcut must not block the uninstall
            }
        }

        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
        }
        catch
        {
            // nothing to remove
        }

        ScheduleDirectoryRemoval(dir);

        if (!quiet)
            Console.WriteLine("UNINSTALLED=" + dir);
        return 0;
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

    /// <summary>
    /// This executable lives inside the folder it must delete, so let cmd remove it
    /// a moment after this process exits. The second pass catches files that were
    /// still locked on the first try.
    /// </summary>
    private static void ScheduleDirectoryRemoval(string dir)
    {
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
            // the folder stays behind; the registry entry is already gone
        }
    }

    private static string? Arg(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        return null;
    }
}
