using System;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Win32;
using WinNotch.UI;

namespace WinNotch;

/// <summary>Notification-area icon: the only UI besides the notch itself.</summary>
public sealed class TrayIcon : IDisposable
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "WinNotch";

    private readonly NotifyIcon _icon;
    private readonly NotchWindow _window;
    private readonly DemoMode _demo;
    private readonly ToolStripMenuItem _hide, _login, _demoItem;

    public TrayIcon(NotchWindow window, DemoMode demo, Action quit)
    {
        _window = window;
        _demo = demo;

        _demoItem = new ToolStripMenuItem("Show Off Demo", null, (_, _) => { _demo.Toggle(); Sync(); });
        _hide = new ToolStripMenuItem("Hide Notch", null, (_, _) => ToggleHidden());
        _login = new ToolStripMenuItem("Open at Login", null, (_, _) => { SetOpenAtLogin(!OpenAtLogin); Sync(); });
        var quitItem = new ToolStripMenuItem("Quit WinNotch", null, (_, _) => quit());

        var menu = new ContextMenuStrip { ShowImageMargin = false, RenderMode = ToolStripRenderMode.System };
        menu.Items.AddRange(new ToolStripItem[] { _demoItem, new ToolStripSeparator(), _hide, _login, new ToolStripSeparator(), quitItem });
        menu.Opening += (_, _) => Sync();

        _icon = new NotifyIcon
        {
            Icon = LoadIcon(),
            Text = "WinNotch",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ToggleHidden(); };
        Sync();
    }

    private void ToggleHidden()
    {
        if (_window.IsVisible) _window.Hide(); else _window.Show();
        Sync();
    }

    private void Sync()
    {
        _hide.Text = _window.IsVisible ? "Hide Notch" : "Show Notch";
        _login.Checked = OpenAtLogin;
        _demoItem.Checked = _demo.Running;
    }

    private static bool OpenAtLogin
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(RunValue) is string;
        }
    }

    private static void SetOpenAtLogin(bool on)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on && Environment.ProcessPath is string exe) key.SetValue(RunValue, $"\"{exe}\"");
        else key.DeleteValue(RunValue, false);
    }

    private static Icon LoadIcon()
    {
        try
        {
            var res = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/WinNotch.ico"));
            if (res != null) return new Icon(res.Stream, SystemInformation.SmallIconSize);
        }
        catch { }
        return SystemIcons.Application;
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
