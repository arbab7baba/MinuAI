using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MinuAI.Setup;

internal static class Program
{
    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int processId);

    [STAThread]
    private static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        // An old Uninstall.exe was a copy of this installer; treat the name as a
        // request to uninstall even when no switch is passed.
        var namedUninstaller = string.Equals(
            Path.GetFileNameWithoutExtension(Environment.ProcessPath), "Uninstall",
            StringComparison.OrdinalIgnoreCase);
        if (namedUninstaller ||
            args.Any(a => a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase)))
        {
            Installer.Uninstall(Arg(args, "--dir"));
            return 0;
        }

        // Silent mode keeps the installer scriptable and testable.
        if (args.Any(a => a.Equals("--silent", StringComparison.OrdinalIgnoreCase)))
        {
            AttachConsole(-1);
            var dir = Arg(args, "--dir") ?? Installer.DefaultDir;
            try
            {
                Installer.InstallAsync(dir, null, null, CancellationToken.None)
                    .GetAwaiter().GetResult();
                Console.WriteLine("INSTALLED=" + dir);
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("INSTALL-FAILED: " + ex.Message);
                return 1;
            }
        }

        Application.Run(new SetupForm());
        return 0;
    }

    private static string? Arg(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        return null;
    }
}
