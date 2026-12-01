using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Notchling.Audio;
using Notchling.Media;
using Notchling.UI;

namespace Notchling;

/// <summary>
/// <c>Notchling.exe --snapshots &lt;folder&gt;</c> plays the demo in simulated time and saves Store
/// screenshots. These are real renders of <see cref="IslandView"/> (the same drawing code the app
/// uses), shown zoomed to 300% at the top of a 1920×1080 frame so the notch reads well in the Store.
/// No window is shown, so this also works on a headless build machine.
/// </summary>
internal static class Snapshots
{
    private const int ScreenW = 1920, ScreenH = 1080;
    private const double Scale = 3.0;

    public static int Run(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var capture = new AudioCapture();              // never started: the demo beat is simulated
            var beat = new BeatEngine(capture);
            var media = new MediaService(Dispatcher.CurrentDispatcher);
            var island = new IslandView(beat, media, new VolumeService { Override = 0.62f });
            island.Width = NotchWindow.CanvasWidth;
            island.Height = NotchWindow.CanvasHeight;
            island.Measure(new Size(island.Width, island.Height));
            island.Arrange(new Rect(0, 0, island.Width, island.Height));
            island.UpdateLayout();

            var wallpaper = MakeWallpaper();
            var shots = new List<string>();
            void Shot(string name, string caption)
            {
                island.InvalidateVisual();
                island.UpdateLayout();
                var path = Path.Combine(folder, name);
                Save(Compose(island, wallpaper, caption), path);
                shots.Add(path);
                Console.WriteLine($"saved {path}");
            }

            const double dt = 1 / 60.0;
            double t = 0;
            void Advance(double until, Func<bool>? stopWhen = null)
            {
                while (t < until)
                {
                    island.Tick(dt);
                    t += dt;
                    if (stopWhen != null && stopWhen()) return;
                }
            }

            // 0) At rest: before any music.
            Advance(1.5);
            Shot("1-at-rest.png", "Lives at the top of your screen");

            // 1) Music starts: the track card.
            var track = DemoMode.CreateTrack("Night Drive Club", "", 84);
            media.Demo = track;
            beat.SimulatedBpm = 124;
            beat.ResetListening();
            island.ShowTrack(track);
            Advance(t + 1.4);
            Shot("2-now-playing.png", "Shows what's playing, in the colors of the album art");

            // 2) Grooving: wings, ^ ^ eyes, a note on a strong beat (just after it lands).
            Advance(t + 4.5);
            int start = beat.BeatCount;
            Advance(t + 4, () => beat.BeatCount > start && beat.BeatCount % 4 == 0);
            Advance(t + 0.75, () => island.RingCount == 0);
            Shot("3-vibing.png", "Grooves to every beat");

            // 3) The drop: quiet build-up, then wide eyes, notes and confetti.
            beat.SimulateDrop(3);
            int drops = beat.DropCount;
            Advance(t + 8, () => beat.DropCount > drops);
            Advance(t + 0.55);
            Shot("4-the-drop.png", "Goes wild when the beat drops");

            // 4) The player (normally opened by hovering).
            Advance(t + 8);                                  // let the post-drop rainbow hype settle
            island.ForcePlayer(8);
            Advance(t + 1.6);
            Advance(t + 1.5, () => island.RingCount == 0);
            Shot("5-player.png", "Hover for the player: seek, skip, play/pause and volume");

            return shots.Count == 5 ? 0 : 1;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 2;
        }
    }

    private static BitmapSource Compose(IslandView island, ImageSource wallpaper, string caption)
    {
        // The notch zoomed to 300%, flush with the top edge, centered.
        var notch = new RenderTargetBitmap((int)(island.Width * Scale), (int)(island.Height * Scale),
            96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        notch.Render(island);

        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawImage(wallpaper, new Rect(0, 0, ScreenW, ScreenH));
            double w = notch.PixelWidth, h = notch.PixelHeight;
            dc.DrawImage(notch, new Rect((ScreenW - w) / 2, 0, w, h));

            var text = new FormattedText(caption, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                54, Brushes.White, 1.0);
            text.TextAlignment = TextAlignment.Center;
            text.MaxTextWidth = ScreenW - 200;
            dc.DrawText(text, new Point(100, ScreenH - 220));
            var sub = new FormattedText("Notchling", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                30, new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)), 1.0);
            sub.TextAlignment = TextAlignment.Center;
            sub.MaxTextWidth = ScreenW - 200;
            dc.DrawText(sub, new Point(100, ScreenH - 130));
        }
        var bmp = new RenderTargetBitmap(ScreenW, ScreenH, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        return bmp;
    }

    /// <summary>A calm dark desktop so the black notch and its glow stand out.</summary>
    private static ImageSource MakeWallpaper()
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var bg = new LinearGradientBrush(Color.FromRgb(0x16, 0x10, 0x2E), Color.FromRgb(0x2A, 0x14, 0x45), 90);
            dc.DrawRectangle(bg, null, new Rect(0, 0, ScreenW, ScreenH));
            void Blob(double x, double y, double r, Color c)
            {
                var b = new RadialGradientBrush(c, Color.FromArgb(0, c.R, c.G, c.B));
                dc.DrawEllipse(b, null, new Point(x, y), r, r);
            }
            Blob(330, 820, 520, Color.FromArgb(90, 0x5B, 0x3B, 0xFF));
            Blob(1620, 700, 600, Color.FromArgb(80, 0xFF, 0x3D, 0x8B));
            Blob(980, 1180, 700, Color.FromArgb(70, 0x22, 0xC5, 0xE8));
        }
        var bmp = new RenderTargetBitmap(ScreenW, ScreenH, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        bmp.Freeze();
        return bmp;
    }

    private static void Save(BitmapSource bmp, string path)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        enc.Save(fs);
    }
}
