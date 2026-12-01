using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Notchling.Audio;
using Notchling.Media;
using Notchling.UI;

namespace Notchling;

/// <summary>
/// "Show Off Demo": a fake 124 BPM track with a build-up and a drop, so the notch can be shown
/// off with nothing playing. Runs ~30 s, then hands back to the real media session.
/// </summary>
public sealed class DemoMode
{
    private readonly Dispatcher _ui;
    private readonly BeatEngine _beat;
    private readonly MediaService _media;
    private readonly IslandView _island;
    private DispatcherTimer? _timer;
    private int _step;

    public bool Running => _timer != null;

    public DemoMode(Dispatcher ui, BeatEngine beat, MediaService media, IslandView island)
    {
        _ui = ui;
        _beat = beat;
        _media = media;
        _island = island;
    }

    public void Toggle()
    {
        if (Running) Stop(); else Start();
    }

    public void Start()
    {
        Stop();
        var np = CreateTrack("Notchling · Demo Mix", "Demo", 41);
        _media.Demo = np;
        _beat.SimulatedBpm = 124;
        _beat.ResetListening();
        _island.ShowTrack(np);

        // Timeline (seconds): 0 track card · 8 build-up starts (drop lands at 11) · 18 open the player · 30 end.
        _step = 0;
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Normal, (_, _) => Advance(), _ui);
        _timer.Start();
    }

    private void Advance()
    {
        _step++;
        switch (_step)
        {
            case 8: _beat.SimulateDrop(3); break;
            case 18: _island.ForcePlayer(7); break;
            case 30: Stop(); break;
        }
    }

    public void Stop()
    {
        _timer?.Stop();
        _timer = null;
        if (_media.Demo != null)
        {
            _media.Demo = null;
            _beat.SimulatedBpm = null;
        }
    }

    /// <summary>The fake track the demo (and the Store screenshots) play.</summary>
    public static NowPlaying CreateTrack(string artist, string appName, double positionSeconds)
    {
        var art = MakeArtwork();
        return new NowPlaying
        {
            Title = "Neon Afterglow",
            Artist = artist,
            AppName = appName,
            IsPlaying = true,
            Duration = TimeSpan.FromSeconds(214),
            PositionAtStamp = TimeSpan.FromSeconds(positionSeconds),
            Stamp = DateTimeOffset.Now,
            Artwork = art,
            Tint = ArtColor.GlowColor(art),
            CanSeek = true,
        };
    }

    /// <summary>A synthwave-ish cover drawn on the fly: sunset gradient, sun, grid.</summary>
    private static BitmapSource MakeArtwork()
    {
        const int size = 256;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var sky = new LinearGradientBrush(Color.FromRgb(0x2B, 0x0B, 0x5E), Color.FromRgb(0xFF, 0x2E, 0x88), 90);
            dc.DrawRectangle(sky, null, new Rect(0, 0, size, size));
            var sun = new LinearGradientBrush(Color.FromRgb(0xFF, 0xE0, 0x5A), Color.FromRgb(0xFF, 0x4F, 0x9A), 90);
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, size, size * 0.62)));
            dc.DrawEllipse(sun, null, new Point(size / 2.0, size * 0.58), 78, 78);
            dc.Pop();
            // Sun stripes
            for (int i = 0; i < 5; i++)
                dc.DrawRectangle(sky, null, new Rect(0, size * 0.42 + i * 9, size, 2 + i * 0.8));
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x14, 0x05, 0x2E)), null, new Rect(0, size * 0.62, size, size * 0.38));
            var grid = new Pen(new SolidColorBrush(Color.FromArgb(200, 0xFF, 0x3D, 0xC8)), 1.4);
            for (int i = 0; i < 7; i++)
            {
                double y = size * 0.62 + Math.Pow(i / 6.0, 1.8) * size * 0.38;
                dc.DrawLine(grid, new Point(0, y), new Point(size, y));
            }
            for (int i = -6; i <= 6; i++)
                dc.DrawLine(grid, new Point(size / 2.0 + i * 8, size * 0.62), new Point(size / 2.0 + i * 60, size));
        }
        var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        bmp.Freeze();
        return bmp;
    }
}
