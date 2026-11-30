using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Notchling.Interop;

namespace Notchling.UI;

/// <summary>
/// A borderless, transparent, always-on-top tool window pinned to the top-center of the primary
/// screen. It's click-through (WS_EX_TRANSPARENT) except while the cursor hovers the island, and
/// it never takes focus (WS_EX_NOACTIVATE) or shows in the taskbar / Alt-Tab (WS_EX_TOOLWINDOW).
/// </summary>
public sealed class NotchWindow : Window
{
    public const double CanvasWidth = 560;
    public const double CanvasHeight = 260;

    private readonly IslandView _island;
    private IntPtr _hwnd;
    private bool _clickThrough = true;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _last;
    private double _topmostTimer;
    private double _fullscreenTimer;
    private bool _fullscreenHidden;
    private double _fade = 1;

    public NotchWindow(IslandView island)
    {
        _island = island;
        Title = "Notchling";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        Width = CanvasWidth;
        Height = CanvasHeight;
        Content = _island;
        Place();

        _island.WantsInputChanged += want => SetClickThrough(!want);
        PreviewMouseWheel += (_, e) => { _island.Wheel(e.Delta); e.Handled = true; };
        SourceInitialized += (_, _) => OnSourceInitialized();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.Invoke(Place);
        CompositionTarget.Rendering += OnFrame;
    }

    private void Place()
    {
        // Center on the primary screen and hang from its very top edge (even above a top taskbar).
        Left = (SystemParameters.PrimaryScreenWidth - CanvasWidth) / 2;
        Top = 0;
    }

    private void OnSourceInitialized()
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        long ex = Native.GetExStyle(_hwnd);
        ex |= Native.WS_EX_TOOLWINDOW | Native.WS_EX_LAYERED | Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT;
        ex &= ~Native.WS_EX_APPWINDOW;
        Native.SetExStyle(_hwnd, ex);
        _clickThrough = true;
    }

    private void SetClickThrough(bool on)
    {
        if (_hwnd == IntPtr.Zero || on == _clickThrough) return;
        _clickThrough = on;
        long ex = Native.GetExStyle(_hwnd);
        ex = on ? ex | Native.WS_EX_TRANSPARENT : ex & ~Native.WS_EX_TRANSPARENT;
        Native.SetExStyle(_hwnd, ex);
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        double now = _clock.Elapsed.TotalSeconds;
        double dt = Math.Clamp(now - _last, 0, 0.05);
        _last = now;
        if (dt <= 0 || !IsVisible) return;

        _island.Tick(dt);

        // Stay above everything, even after other topmost windows (taskbar, overlays) show up.
        _topmostTimer += dt;
        if (_topmostTimer > 2 && _hwnd != IntPtr.Zero)
        {
            _topmostTimer = 0;
            Native.SetWindowPos(_hwnd, Native.HWND_TOPMOST, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }

        // Get out of the way of fullscreen video and games.
        _fullscreenTimer += dt;
        if (_fullscreenTimer > 0.5)
        {
            _fullscreenTimer = 0;
            _fullscreenHidden = Native.ForegroundIsFullscreen(_hwnd);
        }
        double target = _fullscreenHidden ? 0 : 1;
        _fade += (target - _fade) * Math.Min(1, dt * 8);
        Opacity = _fade;
    }
}
