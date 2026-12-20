using System.Drawing;
using System.Windows.Forms;

namespace MinuAI.Setup;

/// <summary>The installer window: pick a folder, install, done.</summary>
internal sealed class SetupForm : Form
{
    private readonly TextBox _path = new() { Dock = DockStyle.Fill, ReadOnly = true };
    private readonly ProgressBar _bar = new() { Dock = DockStyle.Fill, Minimum = 0, Maximum = 100 };
    private readonly Label _status = new() { Dock = DockStyle.Fill, AutoEllipsis = true };
    private readonly Button _install = new() { Text = "نصب MinuAI Pro", AutoSize = true };
    private readonly Button _close = new() { Text = "بستن", AutoSize = true };
    private readonly CheckBox _launch = new()
    {
        Text = "پس از نصب، MinuAI Pro اجرا شود",
        Checked = true,
        AutoSize = true
    };

    public SetupForm()
    {
        Text = "نصب MinuAI Pro " + Installer.Version;
        try
        {
            Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? "")
                ?? SystemIcons.Application;
        }
        catch
        {
            Icon = SystemIcons.Application;
        }
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(560, 300);
        RightToLeft = RightToLeft.Yes;
        RightToLeftLayout = true;
        Font = new Font("Segoe UI", 9.5f);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            Padding = new Padding(18),
            RowCount = 8
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        layout.Controls.Add(new Label
        {
            Text = "MinuAI Pro — یک برنامه برای همه‌ی مدل‌ها، ابزارها و کارها",
            AutoSize = true,
            Font = new Font("Segoe UI", 13f, FontStyle.Bold)
        });
        layout.Controls.Add(new Label
        {
            Text = "این نسخه تجاری است و برای استفاده به کلید لایسنس نیاز دارد.\n" +
                   "This is the commercial edition; a license key is required.",
            AutoSize = true,
            ForeColor = Color.DimGray
        });
        layout.Controls.Add(new Label { Text = "پوشه نصب / Install folder", AutoSize = true });
        layout.Controls.Add(_path);
        layout.Controls.Add(_launch);
        layout.Controls.Add(_status);
        layout.Controls.Add(_bar);

        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            AutoSize = true,
            Dock = DockStyle.Fill
        };
        buttons.Controls.Add(_install);
        buttons.Controls.Add(_close);
        layout.Controls.Add(buttons);

        Controls.Add(layout);
        _path.Text = Installer.DefaultDir;
        _status.Text = Installer.HasRealPayload()
            ? "آماده نصب."
            : "این نصب‌کننده بدون بسته‌ی برنامه ساخته شده است.";
        _install.Enabled = Installer.HasRealPayload();

        _install.Click += async (_, _) => await InstallAsync();
        _close.Click += (_, _) => Close();
    }

    private async Task InstallAsync()
    {
        _install.Enabled = false;
        _close.Enabled = false;
        _bar.Value = 0;
        try
        {
            var status = new Progress<string>(text => _status.Text = text);
            var progress = new Progress<int>(value => _bar.Value = Math.Clamp(value, 0, 100));
            await Installer.InstallAsync(_path.Text, status, progress, CancellationToken.None);
            _bar.Value = 100;
            _status.Text = "نصب کامل شد. / Installation complete.";
            if (_launch.Checked) Installer.Launch(_path.Text);
            _close.Text = "پایان";
            _close.Enabled = true;
            _close.Focus();
        }
        catch (Exception ex)
        {
            _status.Text = "نصب ناموفق بود: " + ex.Message;
            _install.Enabled = true;
            _close.Enabled = true;
        }
    }
}
