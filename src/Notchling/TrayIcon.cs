using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using Notchling.UI;

namespace Notchling;

/// <summary>Notification-area icon: the only UI besides the notch itself.</summary>
public sealed class TrayIcon : IDisposable
{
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
        _login = new ToolStripMenuItem("Open at Login", null, async (_, _) => await ToggleLogin());
        var quitItem = new ToolStripMenuItem("Quit Notchling", null, (_, _) => quit());

        var menu = new ContextMenuStrip { ShowImageMargin = false, RenderMode = ToolStripRenderMode.System };
        menu.Items.AddRange(new ToolStripItem[] { _demoItem, new ToolStripSeparator(), _hide, _login, new ToolStripSeparator(), quitItem });
        menu.Opening += (_, _) => Sync();

        _icon = new NotifyIcon
        {
            Icon = LoadIcon(),
            Text = "Notchling",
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

    private async Task ToggleLogin()
    {
        bool on = !await Startup.IsEnabledAsync();
        var problem = await Startup.SetEnabledAsync(on);
        if (problem != null) _icon.ShowBalloonTip(6000, "Notchling", problem, ToolTipIcon.Info);
        Sync();
    }

    private async void Sync()
    {
        _hide.Text = _window.IsVisible ? "Hide Notch" : "Show Notch";
        _demoItem.Checked = _demo.Running;
        try { _login.Checked = await Startup.IsEnabledAsync(); } catch { }
    }

    private static Icon LoadIcon()
    {
        try
        {
            var res = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/Notchling.ico"));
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
