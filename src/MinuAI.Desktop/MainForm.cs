using System.Drawing;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace MinuAI.Desktop;

/// <summary>The real desktop window: the dashboard runs inside WebView2.</summary>
public sealed class MainForm : Form
{
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill };
    private readonly string _url;
    private readonly bool _hideOnClose;

    public MainForm(string url, bool hideOnClose = true)
    {
        _url = url;
        _hideOnClose = hideOnClose;
        Text = "MinuAI Pro";
        Width = 1180;
        Height = 800;
        MinimumSize = new Size(900, 620);
        StartPosition = FormStartPosition.CenterScreen;
        Icon = AppIcon.Load();
        Controls.Add(_web);
        Load += async (_, _) => await InitializeAsync();
    }

    private async Task InitializeAsync()
    {
        try
        {
            var userData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MinuAI", "WebView2");
            var environment = await CoreWebView2Environment.CreateAsync(null, userData);
            await _web.EnsureCoreWebView2Async(environment);
            _web.CoreWebView2.Settings.AreDevToolsEnabled = false;
            _web.CoreWebView2.Settings.IsStatusBarEnabled = false;
            _web.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
            _web.Source = new Uri(_url);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "The embedded browser could not start, so MinuAI Pro will open in your default browser.\n\n" +
                ex.Message,
                "MinuAI Pro", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            Program.OpenDashboard(_url);
            Close();
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_hideOnClose && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnFormClosing(e);
    }
}
