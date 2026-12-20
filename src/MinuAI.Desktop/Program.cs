using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using MinuAI.Core;
using MinuAI.Core.Licensing;

namespace MinuAI.Desktop;

internal static class Program
{
    private const string MutexName = @"Local\MinuAI.Desktop";
    private const string AppUserModelId = "MinuAI.Desktop.Main";

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Any(a => a.Equals("--reset-password", StringComparison.OrdinalIgnoreCase)))
        {
            ResetPassword();
            return;
        }

        // Give the taskbar and Start menu a stable identity so a pinned MinuAI
        // keeps the MinuAI icon instead of the generic host icon.
        try { SetCurrentProcessExplicitAppUserModelID(AppUserModelId); }
        catch { /* older shells: ignore */ }

#if MINUAI_COMMERCIAL
        LicensePolicy.Required = true;
#endif

        using var mutex = new Mutex(true, MutexName, out var created);
        if (!created)
        {
            MessageBox.Show(
                "MinuAI Pro is already running. Open its dashboard in the browser.",
                "MinuAI Pro", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        AppRuntime runtime;
        try
        {
            runtime = new AppRuntime();
        }
        catch (Exception ex)
        {
            MessageBox.Show("MinuAI Pro could not load its settings:\n" + ex.Message,
                "MinuAI Pro", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        var session = new AdminSession();
        var api = new AdminApi(runtime, session, () =>
        {
            Application.Exit();
            return Task.CompletedTask;
        });

        var port = runtime.StartGatewayAsync(api.Map).GetAwaiter().GetResult();
        if (port == 0)
        {
            MessageBox.Show("MinuAI Pro could not start its local server on ports 20130-20141.",
                "MinuAI Pro", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        var url = "http://127.0.0.1:" + port;

        // The commercial build checks in with the license server in the
        // background; an unreachable server never blocks the app.
        if (runtime.License.Required)
        {
            _ = Task.Run(async () =>
            {
                try { await runtime.License.RevalidateAsync(runtime.Version); }
                catch { /* offline is fine */ }
            });
        }

        using var form = new MainForm(url);
        var windows = new List<MainForm> { form };
        using var tray = new NotifyIcon
        {
            Icon = AppIcon.Load(),
            Text = "MinuAI Pro — " + url,
            Visible = true,
            ContextMenuStrip = BuildMenu(url, form, windows)
        };
        tray.DoubleClick += (_, _) => ShowWindow(form);

        if (runtime.State.Settings.OpenBrowserOnStart) form.Show();

        Application.Run(form);
        runtime.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    private static ContextMenuStrip BuildMenu(string url, Form form, List<MainForm> windows)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open MinuAI Pro", null, (_, _) => ShowWindow(form));
        menu.Items.Add("New window", null, (_, _) =>
        {
            var extra = new MainForm(url, hideOnClose: false);
            windows.Add(extra);
            extra.FormClosed += (_, _) => windows.Remove(extra);
            extra.Show();
        });
        menu.Items.Add("Open in browser", null, (_, _) => OpenDashboard(url));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit MinuAI Pro", null, (_, _) => Application.Exit());
        return menu;
    }

    private static void ShowWindow(Form form)
    {
        form.Show();
        if (form.WindowState == FormWindowState.Minimized)
            form.WindowState = FormWindowState.Normal;
        form.Activate();
    }

    public static void OpenDashboard(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            MessageBox.Show("Open this address in your browser:\n" + url,
                "MinuAI Pro", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private static void ResetPassword()
    {
        try
        {
            var store = new Store();
            var state = store.Load();
            state.Password = null;
            store.Save(state);
            MessageBox.Show(
                "The dashboard password was cleared. Start MinuAI Pro and set a new one.\n" +
                "Providers, models and API keys were kept.",
                "MinuAI Pro", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show("Could not reset the password:\n" + ex.Message,
                "MinuAI Pro", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
