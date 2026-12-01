using System;
using System.Threading;
using Notchling.Audio;
using Notchling.Media;
using Notchling.UI;
using Wpf = System.Windows;

namespace Notchling;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Store screenshots: render the real notch offscreen to PNGs, then exit.
        if (args.Length >= 2 && args[0] == "--snapshots")
        {
            Environment.ExitCode = Snapshots.Run(args[1]);
            return;
        }

        // One notch is plenty.
        using var mutex = new Mutex(true, @"Local\Notchling.SingleInstance", out bool first);
        if (!first) return;

        Startup.MigrateFromWinNotch();

        var app = new Wpf.Application { ShutdownMode = Wpf.ShutdownMode.OnExplicitShutdown };
        var capture = new AudioCapture();
        var beat = new BeatEngine(capture);
        var media = new MediaService(app.Dispatcher);
        var volume = new VolumeService();
        var island = new IslandView(beat, media, volume);
        var window = new NotchWindow(island);
        var demo = new DemoMode(app.Dispatcher, beat, media, island);
        using var tray = new TrayIcon(window, demo, () =>
        {
            capture.Stop();
            app.Shutdown();
        });

        app.Startup += async (_, _) =>
        {
            window.Show();
            capture.Start();
            await media.StartAsync();
        };
        app.DispatcherUnhandledException += (_, e) =>
        {
            // Never take the desktop down with us over a cosmetic glitch.
            System.Diagnostics.Debug.WriteLine($"Notchling: {e.Exception}");
            e.Handled = true;
        };
        app.Run();
        capture.Dispose();
    }
}
