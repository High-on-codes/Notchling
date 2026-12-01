using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Notchling.Audio;
using Notchling.Interop;
using Notchling.Media;

namespace Notchling.UI;

/// <summary>
/// The notch itself: a black island hanging from the top edge with two glowing eyes.
/// Everything is drawn by hand every frame and driven by springs, so it morphs like liquid.
/// Input is polled (cursor position + physical button state) rather than event-driven.
/// </summary>
public sealed class IslandView : FrameworkElement
{
    private enum Mode { Sleep, Face, Music, Track, Player }
    private enum Mood { Normal, Happy, Wide, Closed }
    private enum Hit { None, Previous, PlayPause, Next, Progress, Volume, Art }

    private readonly BeatEngine _beat;
    private readonly MediaService _media;
    private readonly VolumeService _volume;

    /// <summary>Raised when the notch starts or stops wanting the mouse (hover).</summary>
    public event Action<bool>? WantsInputChanged;

    // Time
    private double _t;
    private double _lastActivity;

    // Mode
    private Mode _mode = Mode.Face;
    private Mode _contentMode = Mode.Face;
    private double _contentAlpha = 1;
    private double _trackUntil = -1;
    private double _forcePlayerUntil = -1;
    private NowPlaying? _shownTrack;

    // Shape
    private Spring _w = new(136), _h = new(30), _r = new(14);
    private Spring _bounce = new(0, 210, 14);
    private double _shake;

    // Eyes
    private Spring _eyeX, _eyeY, _eyeSpread = new(22), _eyeScale = new(1.2);
    private Spring _tilt = new(0, 140, 13);
    private double _squish;
    private Point _look;
    private double _blink, _blinkStart = -1, _nextBlink = 2;
    private double _nextGlance = 8;
    private (Point p, double until)? _lookOverride;

    // Groove
    private int _lastBeatCount, _lastDropCount;
    private double _dropUntil = -1;
    private double _hueShift;
    private Color _tint = DefaultTint;
    private static readonly Color DefaultTint = Color.FromRgb(0xFF, 0x4D, 0x79);

    // Hover / clicks (polled)
    private bool _hover;
    private double _inside, _outside;
    private Point _cursor = new(-9999, -9999);
    private bool _wasDown;
    private Hit _pressHit = Hit.None;
    private bool _scrubbing;
    private double _scrubFrac;
    private double _volumeShownUntil = -1;
    private readonly List<(Rect rect, Hit hit)> _hits = new();
    private readonly Dictionary<Hit, Spring> _press = new();

    // Particles
    private enum Kind { Note, Confetti, Zzz }
    private struct Particle
    {
        public Kind Kind;
        public Point Pos;
        public Vector Vel;
        public Color Color;
        public double Spin, Rot, Age, Life, Size;
        public string Glyph;
    }
    private readonly List<Particle> _particles = new();
    private readonly List<(double age, double strength)> _rings = new();
    private readonly Random _rng = new();

    private readonly float[] _eq = new float[5];
    private readonly Dictionary<string, FormattedText> _textCache = new();

    private static readonly Typeface UiFont = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface UiFontBold = new(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface SymbolFont = new(new FontFamily("Segoe UI Symbol, Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    /// <summary>A plain drawing surface; the island draws its two layers through these.</summary>
    private sealed class Layer : FrameworkElement
    {
        private readonly Action<DrawingContext> _draw;
        public Layer(Action<DrawingContext> draw) { _draw = draw; IsHitTestVisible = false; }
        protected override void OnRender(DrawingContext dc) => _draw(dc);
    }

    private readonly Layer _glowLayer;
    private readonly Layer _contentLayer;

    protected override int VisualChildrenCount => 2;
    protected override Visual GetVisualChild(int index) => index == 0 ? _glowLayer : _contentLayer;

    protected override Size MeasureOverride(Size available)
    {
        _glowLayer.Measure(available);
        _contentLayer.Measure(available);
        return new Size(double.IsInfinity(available.Width) ? 0 : available.Width,
                        double.IsInfinity(available.Height) ? 0 : available.Height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var r = new Rect(final);
        _glowLayer.Arrange(r);
        _contentLayer.Arrange(r);
        return final;
    }

    public IslandView(BeatEngine beat, MediaService media, VolumeService volume)
    {
        _glowLayer = new Layer(RenderGlow)
        {
            Effect = new System.Windows.Media.Effects.BlurEffect
            {
                Radius = 22,
                KernelType = System.Windows.Media.Effects.KernelType.Gaussian,
                RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance,
            },
        };
        _contentLayer = new Layer(RenderContent);
        AddVisualChild(_glowLayer);
        AddVisualChild(_contentLayer);

        _beat = beat;
        _media = media;
        _volume = volume;
        _eyeX = new Spring(0);
        _eyeY = new Spring(15);
        IsHitTestVisible = true;
        SnapsToDevicePixels = false;
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        _media.TrackChanged += OnTrackChanged;
    }

    private double Cx => ActualWidth / 2;

    // ---- Public reactions ----------------------------------------------------------------

    public void ShowTrack(NowPlaying np)
    {
        _shownTrack = np;
        _trackUntil = _t + 4.2;
        _bounce.Velocity += 160;
        _lastActivity = _t;
    }

    public void ForcePlayer(double seconds) => _forcePlayerUntil = _t + seconds;

    /// <summary>Shockwave rings currently on screen (screenshots wait for zero).</summary>
    internal int RingCount => _rings.Count;

    /// <summary>Mouse wheel over the notch: nudge the system volume.</summary>
    public void Wheel(int delta)
    {
        _volume.Volume += delta > 0 ? 0.04f : -0.04f;
        _volumeShownUntil = _t + 1.4;
    }

    private void OnTrackChanged(NowPlaying np)
    {
        _beat.ResetListening();
        if (_mode != Mode.Player) ShowTrack(np);
    }

    private void OnBeat()
    {
        bool hyped = _beat.Hyped;
        _bounce.Velocity += _mode == Mode.Player ? 25 : (hyped ? 130 : 60);
        bool strong = _beat.BeatCount % 4 == 0 || _beat.BeatStrength > 1.4 || hyped;
        if (strong)
        {
            SpawnNotes(hyped ? 2 : 1);
            _rings.Add((0, hyped ? 1.0 : 0.6));
        }
    }

    private void OnDrop()
    {
        _dropUntil = _t + 0.9;
        _bounce.Velocity += 420;
        SpawnNotes(12);
        BurstConfetti(30);
        _rings.Add((0, 1.6));
        _rings.Add((-0.12, 1.2));
    }

    // ---- Frame ---------------------------------------------------------------------------

    public void Tick(double dt)
    {
        if (_t == 0) { _eyeX.Value = Cx; _eyeY.Value = 15; }
        _t += dt;
        _beat.Update((float)dt);
        var np = _media.Current;
        bool playing = np?.IsPlaying == true;
        if (playing) _lastActivity = _t;

        PollCursor(dt, np);
        PollClicks(np);

        // Pick a mode.
        Mode mode;
        if ((_hover && np != null) || _t < _forcePlayerUntil) mode = Mode.Player;
        else if (_t < _trackUntil && _shownTrack != null) mode = Mode.Track;
        else if (playing) mode = Mode.Music;
        else if (_t - _lastActivity > 120 && !_hover) mode = Mode.Sleep;
        else mode = Mode.Face;
        if (mode != _mode)
        {
            if (_mode == Mode.Sleep) _bounce.Velocity += 120; // waking up
            _mode = mode;
        }

        // Tint: sampled from the album art; rainbow-shifts while hyped.
        Color target = np?.Tint ?? DefaultTint;
        _tint = ArtColor.Mix(_tint, target, Math.Min(1, dt * 3));
        _hueShift = _beat.Hyped ? _hueShift + dt * 0.35 : _hueShift * Math.Max(0, 1 - dt * 2);

        // Beats & drops.
        bool grooving = Grooving;
        if (_beat.BeatCount != _lastBeatCount)
        {
            _lastBeatCount = _beat.BeatCount;
            if (grooving) OnBeat();
        }
        if (_beat.DropCount != _lastDropCount)
        {
            _lastDropCount = _beat.DropCount;
            if (playing) OnDrop();
        }

        // Morph.
        var g = Target(_mode);
        double hype = _beat.Hyped ? 1.6 : 1;
        double pulseW = grooving ? _beat.Beat * (_mode == Mode.Player ? 4 : 9) * hype : 0;
        double pulseH = grooving ? _beat.Beat * (_mode == Mode.Player ? 1 : 2.5) * hype : 0;
        _w.Step(g.w + pulseW, dt);
        _h.Step(g.h + pulseH, dt);
        _r.Step(g.r, dt);
        _bounce.Step(0, dt);
        _shake = _beat.DropPulse > 0.3 && playing ? Math.Sin(_t * 70) * 5 * (_beat.DropPulse - 0.3) : 0;

        // Content cross-fade.
        if (_contentMode != _mode)
        {
            _contentAlpha -= dt * 9;
            if (_contentAlpha <= 0) { _contentAlpha = 0; _contentMode = _mode; }
        }
        else
        {
            bool arrived = Math.Abs(_w.Value - g.w) < 18 && Math.Abs(_h.Value - g.h) < 10;
            if (arrived) _contentAlpha = Math.Min(1, _contentAlpha + dt * 6);
        }

        UpdateEyes(dt, grooving);
        UpdateParticles(dt);
        _glowLayer.InvalidateVisual();
        _contentLayer.InvalidateVisual();
    }

    private bool Grooving =>
        _media.Current?.IsPlaying == true && _beat.Grooving &&
        (_mode == Mode.Music || _mode == Mode.Track || _mode == Mode.Player);

    private (double w, double h, double r) Target(Mode m) => m switch
    {
        Mode.Sleep => (110, 24, 12),
        Mode.Face => (_hover ? 150 : 136, _hover ? 32 : 30, 15),
        Mode.Music => (236, 32, 16),
        Mode.Track => (372, 84, 28),
        Mode.Player => (420, 176, 34),
        _ => (136, 30, 15),
    };

    private Rect IslandRect
    {
        get
        {
            double w = Math.Max(40, _w.Value), h = Math.Max(16, _h.Value + _bounce.Value * 0.6);
            return new Rect(Cx - w / 2 + _shake, 0, w, h);
        }
    }

    // ---- Input (polled) ------------------------------------------------------------------

    private void PollCursor(double dt, NowPlaying? np)
    {
        if (Native.GetCursorPos(out var p) && PresentationSource.FromVisual(this) != null)
        {
            try { _cursor = PointFromScreen(new Point(p.X, p.Y)); } catch { }
        }
        var isl = IslandRect;
        // Generous zone: the top edge strip above the pill counts too, so flicking to the top works.
        Rect zone = _hover
            ? new Rect(isl.X - 16, 0, isl.Width + 32, isl.Height + 20)
            : new Rect(isl.X - 12, 0, isl.Width + 24, isl.Height + 8);
        bool inZone = zone.Contains(_cursor);
        if (inZone) { _inside += dt; _outside = 0; } else { _outside += dt; _inside = 0; }

        bool hover = _hover;
        if (!hover && _inside > 0.06) hover = true;
        if (hover && _outside > 0.35 && !_scrubbing && _pressHit == Hit.None) hover = false;
        if (hover != _hover)
        {
            _hover = hover;
            if (hover) { _lastActivity = _t; _trackUntil = -1; }
            WantsInputChanged?.Invoke(hover);
        }

        // Eyes follow the cursor when idle.
        var eye = new Point(_eyeX.Value, _eyeY.Value);
        var d = _cursor - eye;
        double len = Math.Max(d.Length, 1);
        double reach = Math.Min(len / 300, 1);
        var lt = new Point(d.X / len * reach, d.Y / len * reach);
        if (_t > _nextGlance && len > 400)
        {
            _lookOverride = (new Point(_rng.NextDouble() * 2 - 1, _rng.NextDouble()), _t + 1.1);
            _nextGlance = _t + 7 + _rng.NextDouble() * 7;
        }
        if (_lookOverride is { } lo) { if (_t < lo.until) lt = lo.p; else _lookOverride = null; }
        if (_mode == Mode.Track) lt = new Point(-1, 0.3); // admire the album art
        _look.X += (lt.X - _look.X) * Math.Min(1, dt * 10);
        _look.Y += (lt.Y - _look.Y) * Math.Min(1, dt * 10);
    }

    private void PollClicks(NowPlaying? np)
    {
        bool down = Native.PrimaryButtonDown();
        Hit at = HitAt(_cursor);
        if (down && !_wasDown && _hover)
        {
            _pressHit = at;
            if (at != Hit.None) Press(at); // registers the spring
            if (at == Hit.Progress) { _scrubbing = true; }
        }
        if (down && _hover)
        {
            if (_scrubbing) _scrubFrac = FractionIn(Hit.Progress, _cursor.X);
            if (_pressHit == Hit.Volume)
            {
                _volume.Volume = (float)FractionIn(Hit.Volume, _cursor.X);
                _volumeShownUntil = _t + 1.2;
            }
        }
        if (!down && _wasDown)
        {
            if (_scrubbing) _media.Seek(_scrubFrac);
            else if (_pressHit != Hit.None && at == _pressHit) Fire(at);
            _scrubbing = false;
            _pressHit = Hit.None;
        }
        _wasDown = down;
    }

    private ref Spring Press(Hit h)
    {
        if (!_press.ContainsKey(h)) _press[h] = new Spring(1, 400, 22);
        return ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrNullRef(_press, h);
    }

    private void Fire(Hit h)
    {
        ref var s = ref Press(h);
        s.Velocity -= 6; // squish the button
        switch (h)
        {
            case Hit.PlayPause: _media.PlayPause(); _bounce.Velocity += 40; break;
            case Hit.Next: _media.Next(); break;
            case Hit.Previous: _media.Previous(); break;
            case Hit.Art: _media.PlayPause(); break;
        }
    }

    private Hit HitAt(Point p)
    {
        for (int i = _hits.Count - 1; i >= 0; i--)
            if (_hits[i].rect.Contains(p)) return _hits[i].hit;
        return Hit.None;
    }

    private double FractionIn(Hit h, double x)
    {
        foreach (var (rect, hit) in _hits)
            if (hit == h) return Math.Clamp((x - rect.X - 6) / Math.Max(1, rect.Width - 12), 0, 1);
        return 0;
    }

    // ---- Eyes ----------------------------------------------------------------------------

    private void UpdateEyes(double dt, bool grooving)
    {
        var isl = IslandRect;
        double ex = Cx, ey = isl.Height / 2, spread = 22, scale = 1.2;
        switch (_mode)
        {
            case Mode.Sleep: ey = isl.Height / 2 + 1; spread = 20; scale = 1.05; break;
            case Mode.Face: ex = Cx + _look.X * 4; ey = isl.Height / 2 + _look.Y * 1.4; break;
            case Mode.Music: ex = Cx + _look.X * 2; ey = isl.Height / 2; spread = 20; break;
            case Mode.Track: ex = isl.Right - 44; ey = isl.Height / 2; spread = 16; scale = 1.35; break;
            case Mode.Player: ex = isl.Right - 46; ey = 34; spread = 16; scale = 1.35; break;
        }
        double hype = _beat.Hyped ? 1.6 : 1;
        if (grooving)
        {
            ey -= _beat.Beat * 3.4 * hype;                                // nod on the beat
            scale *= 1 + _beat.Beat * 0.08 * hype + (_t < _dropUntil ? 0.35 : 0);
            double side = _beat.BeatCount % 2 == 0 ? 1 : -1;             // sway each beat
            _tilt.Step(side * 0.14 * hype, dt);
            _squish = _beat.Beat * hype;
        }
        else
        {
            _tilt.Step(0, dt);
            _squish *= Math.Max(0, 1 - dt * 12);
            if (_mode == Mode.Music) ey += Math.Sin(_t * 2 * Math.PI * 1.9) * 1.2;
            if (_mode == Mode.Sleep) ey += Math.Sin(_t * 1.6) * 0.8;     // breathing
        }
        _eyeX.Step(ex, dt);
        _eyeY.Step(ey, dt);
        _eyeSpread.Step(spread, dt);
        _eyeScale.Step(scale, dt);

        // Blinks.
        if (_t > _nextBlink && _blinkStart < 0) _blinkStart = _t;
        if (_blinkStart >= 0)
        {
            double p = (_t - _blinkStart) / 0.14;
            if (p >= 1)
            {
                _blink = 0; _blinkStart = -1;
                _nextBlink = _t + (_rng.NextDouble() < 0.2 ? 0.22 : 2.5 + _rng.NextDouble() * 3.5);
            }
            else _blink = Math.Sin(p * Math.PI);
        }
    }

    private Mood EyeMood
    {
        get
        {
            if (_mode == Mode.Sleep) return Mood.Closed;
            bool playing = _media.Current?.IsPlaying == true;
            if (_t < _dropUntil && playing) return Mood.Wide;
            if (Grooving)
            {
                // Vibing: shut in bliss most of the time, opening every couple of bars to look around.
                if (_beat.Hyped || _beat.BeatCount % 8 < 6) return Mood.Happy;
                return Mood.Normal;
            }
            if (_hover && _mode != Mode.Player) return Mood.Happy;
            return Mood.Normal;
        }
    }

    private Color EyeTint
    {
        get
        {
            var white = Color.FromRgb(0xF7, 0xF7, 0xFA);
            return _mode switch
            {
                Mode.Music or Mode.Track or Mode.Player => ArtColor.Mix(GlowTint, white, 0.55),
                Mode.Sleep => Color.FromRgb(0xB8, 0xBC, 0xC8),
                _ => white,
            };
        }
    }

    private Color GlowTint
    {
        get
        {
            if (_hueShift < 0.001) return _tint;
            var hyped = ArtColor.Hue(ArtColor.HueOf(_tint) + _hueShift, 0.7, 1);
            return ArtColor.Mix(_tint, hyped, Math.Min(1, _hueShift * 4));
        }
    }

    // ---- Particles -----------------------------------------------------------------------

    private void SpawnNotes(int count)
    {
        var isl = IslandRect;
        for (int i = 0; i < count; i++)
        {
            double side = _rng.Next(2) == 0 ? -1 : 1;
            double size = 11 + _rng.NextDouble() * 6;
            _particles.Add(new Particle
            {
                Kind = Kind.Note,
                Pos = new Point(isl.X + isl.Width / 2 + side * isl.Width * (0.2 + _rng.NextDouble() * 0.25), isl.Bottom + 2),
                Vel = new Vector(side * (15 + _rng.NextDouble() * 40), 20 + _rng.NextDouble() * 26),
                Color = GlowTint,
                Spin = _rng.NextDouble() * 3 - 1.5,
                Life = 1.8,
                Size = size,
                Glyph = size > 14 ? "♫" : "♪",
            });
        }
    }

    private void BurstConfetti(int count)
    {
        var isl = IslandRect;
        Color[] palette =
        {
            GlowTint, Color.FromRgb(0xFF, 0xD1, 0x4A), Color.FromRgb(0x4A, 0xE3, 0xFF),
            Color.FromRgb(0x9B, 0x6B, 0xFF), Color.FromRgb(0x5B, 0xF2, 0x8C), Color.FromRgb(0xFF, 0x6B, 0xB5),
        };
        for (int i = 0; i < count; i++)
        {
            double a = Math.PI * (0.05 + _rng.NextDouble() * 0.9); // fan out downward
            double speed = 120 + _rng.NextDouble() * 220;
            _particles.Add(new Particle
            {
                Kind = Kind.Confetti,
                Pos = new Point(isl.X + isl.Width / 2 + (_rng.NextDouble() - 0.5) * isl.Width * 0.6, isl.Bottom - 4),
                Vel = new Vector(Math.Cos(a) * speed, Math.Sin(a) * speed * 0.6),
                Color = palette[_rng.Next(palette.Length)],
                Spin = (_rng.NextDouble() - 0.5) * 18,
                Life = 1.6 + _rng.NextDouble() * 0.6,
                Size = 4 + _rng.NextDouble() * 4,
                Glyph = "",
            });
        }
    }

    private void UpdateParticles(double dt)
    {
        if (_mode == Mode.Sleep && _rng.NextDouble() < dt * 0.45)
        {
            var isl = IslandRect;
            _particles.Add(new Particle
            {
                Kind = Kind.Zzz, Pos = new Point(isl.Right - 8, isl.Bottom - 2), Vel = new Vector(14, 14),
                Color = Color.FromRgb(0xB8, 0xBC, 0xC8), Life = 2.2, Size = 9, Glyph = "z",
            });
        }
        for (int i = _particles.Count - 1; i >= 0; i--)
        {
            var p = _particles[i];
            p.Age += dt;
            if (p.Kind == Kind.Confetti) { p.Vel.Y += 300 * dt; p.Vel.X *= Math.Pow(0.4, dt); }
            if (p.Kind == Kind.Note) p.Vel.X += Math.Sin(p.Age * 6) * 40 * dt;
            if (p.Kind == Kind.Zzz) p.Vel.X = Math.Sin(p.Age * 3) * 12;
            p.Pos += p.Vel * dt;
            p.Rot += p.Spin * dt;
            if (p.Age > p.Life || p.Pos.Y > ActualHeight + 10) _particles.RemoveAt(i);
            else _particles[i] = p;
        }
        for (int i = _rings.Count - 1; i >= 0; i--)
        {
            var r = _rings[i];
            r.age += dt;
            if (r.age > 0.7) _rings.RemoveAt(i); else _rings[i] = r;
        }
        foreach (var key in new List<Hit>(_press.Keys))
        {
            var s = _press[key];
            s.Step(1, dt);
            _press[key] = s;
        }
    }

    // ---- Drawing -------------------------------------------------------------------------

    /// <summary>How brightly the halo glows right now (0 = off).</summary>
    private double GlowIntensity
    {
        get
        {
            if (_mode == Mode.Sleep) return 0;
            bool playing = _media.Current?.IsPlaying == true;
            return playing ? 0.35 + _beat.Bass * 0.5 + _beat.Beat * 0.35 + _beat.DropPulse * 0.8 : (_hover ? 0.12 : 0);
        }
    }

    /// <summary>
    /// The halo: the pill's own shape in the glow color, softened by a real Gaussian blur on its
    /// layer (see <see cref="_glowLayer"/>), so it breathes with the bass without banding.
    /// </summary>
    private void RenderGlow(DrawingContext dc)
    {
        double intensity = GlowIntensity;
        if (intensity <= 0.01) return;
        var isl = IslandRect;
        var glow = GlowTint;
        double grow = 3 + _beat.Bass * 5;
        var halo = new Rect(isl.X - grow, isl.Y, isl.Width + grow * 2, isl.Height + grow);
        dc.DrawGeometry(Brush(glow, Math.Min(0.9, intensity * 0.55)), null, Shape(halo, _r.Value + grow, 7));
    }

    private void RenderContent(DrawingContext dc)
    {
        _hits.Clear();
        var isl = IslandRect;
        var glow = GlowTint;
        double intensity = GlowIntensity;

        // Shockwave rings on strong beats.
        foreach (var (age, strength) in _rings)
        {
            if (age < 0) continue;
            double p = age / 0.7;
            double grow = 4 + p * 34 * strength;
            var ring = new Rect(isl.X - grow, isl.Y, isl.Width + grow * 2, isl.Height + grow);
            dc.DrawGeometry(null, Pen(glow, 0.55 * Math.Pow(1 - p, 2) * Math.Min(1, strength), 2.2 * (1 - p) + 0.4),
                Shape(ring, _r.Value + grow, 7));
        }

        // The pill.
        var shape = Shape(isl, _r.Value, 7);
        dc.DrawGeometry(Brushes.Black, null, shape);
        if (intensity > 0.01)
        {
            // Hairline rim lit by the music.
            dc.DrawGeometry(null, Pen(glow, Math.Min(0.6, intensity * 0.45), 1), Shape(Inset(isl, 0.5), _r.Value - 0.5, 7));
        }

        dc.PushClip(shape);
        dc.PushOpacity(_contentAlpha);
        switch (_contentMode)
        {
            case Mode.Music: DrawWings(dc, isl); break;
            case Mode.Track: DrawTrack(dc, isl); break;
            case Mode.Player: DrawPlayer(dc, isl); break;
        }
        dc.Pop();
        DrawEyes(dc);
        dc.Pop();

        DrawParticles(dc);
    }

    /// <summary>Notch outline: flat top flush with the screen edge, little inverse "ears", round bottom.</summary>
    private static Geometry Shape(Rect rc, double radius, double ear)
    {
        double r = Math.Max(2, Math.Min(radius, Math.Min(rc.Height - 1, rc.Width / 2)));
        double s = ear;
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new Point(rc.Left - s, rc.Top), true, true);
            c.BezierTo(new Point(rc.Left - s * 0.2, rc.Top), new Point(rc.Left, rc.Top + s * 0.2), new Point(rc.Left, rc.Top + s), true, true);
            c.LineTo(new Point(rc.Left, rc.Bottom - r), true, true);
            c.BezierTo(new Point(rc.Left, rc.Bottom - r * 0.45), new Point(rc.Left + r * 0.45, rc.Bottom), new Point(rc.Left + r, rc.Bottom), true, true);
            c.LineTo(new Point(rc.Right - r, rc.Bottom), true, true);
            c.BezierTo(new Point(rc.Right - r * 0.45, rc.Bottom), new Point(rc.Right, rc.Bottom - r * 0.45), new Point(rc.Right, rc.Bottom - r), true, true);
            c.LineTo(new Point(rc.Right, rc.Top + s), true, true);
            c.BezierTo(new Point(rc.Right, rc.Top + s * 0.2), new Point(rc.Right + s * 0.2, rc.Top), new Point(rc.Right + s, rc.Top), true, true);
        }
        g.Freeze();
        return g;
    }

    private static Rect Inset(Rect r, double d) => new(r.X + d, r.Y - 1, Math.Max(0, r.Width - 2 * d), Math.Max(0, r.Height - d + 1));

    // Compact "wings": a bobbing note on the left, a live equalizer on the right.
    private void DrawWings(DrawingContext dc, Rect isl)
    {
        var tint = GlowTint;
        double midY = isl.Height / 2;
        double bob = Grooving ? -_beat.Beat * 2.5 : Math.Sin(_t * 3) * 0.8;
        var note = Text("♪", 15, tint, SymbolFont);
        dc.PushTransform(new RotateTransform(_tilt.Value * 57.3 * 0.6, isl.X + 26, midY));
        dc.DrawText(note, new Point(isl.X + 26 - note.Width / 2, midY - note.Height / 2 + bob));
        dc.Pop();
        DrawEqualizer(dc, new Point(isl.Right - 42, midY - 7), 5, 14, tint);
    }

    private void DrawEqualizer(DrawingContext dc, Point origin, int bars, double height, Color color)
    {
        var spec = _beat.Spectrum;
        bool live = spec[2] + spec[6] + spec[10] > 0.05;
        int[] pick = { 1, 4, 8, 12, 17 };
        var brush = Brush(color, 1);
        for (int i = 0; i < bars; i++)
        {
            double v;
            if (live)
            {
                int b = pick[Math.Min(i, pick.Length - 1)];
                v = Math.Max(spec[b], spec[Math.Min(spec.Length - 1, b + 1)]);
                v = Math.Clamp((v - 0.25) / 0.6, 0.12, 1);
            }
            else
            {
                double ph = _t * (5.2 + i * 1.3) + i * 1.7;
                double wob = Math.Abs(Math.Sin(ph) * Math.Cos(ph * 0.37 + i));
                v = 0.25 + 0.6 * wob * Math.Max(0.4, _beat.Level * 2);
            }
            _eq[i] += (float)((v - _eq[i]) * 0.5);
            double bh = Math.Max(3, height * _eq[i]);
            var r = new Rect(origin.X + i * 5.2, origin.Y + (height - bh) / 2, 3, bh);
            dc.DrawRoundedRectangle(brush, null, r, 1.5, 1.5);
        }
    }

    // Track change: art + title + artist, slides in for a few seconds.
    private void DrawTrack(DrawingContext dc, Rect isl)
    {
        var np = _shownTrack ?? _media.Current;
        if (np == null) return;
        var art = new Rect(isl.X + 16, 14, 56, 56);
        DrawArt(dc, np, art, 13);
        double tx = art.Right + 14, tw = isl.Right - 80 - tx;
        var small = Text(string.IsNullOrEmpty(np.AppName) ? "Now playing" : $"Now playing · {np.AppName}", 10.5, Gray, UiFont, tw);
        dc.DrawText(small, new Point(tx, 18));
        dc.DrawText(Text(np.Title, 15, Colors.White, UiFontBold, tw), new Point(tx, 32));
        dc.DrawText(Text(np.Artist, 12, LightGray, UiFont, tw), new Point(tx, 52));
    }

    // Hover: the full player.
    private void DrawPlayer(DrawingContext dc, Rect isl)
    {
        var np = _media.Current;
        if (np == null) return;
        var tint = GlowTint;

        // Background visualizer: the spectrum rising faintly from the bottom edge.
        var spec = _beat.Spectrum;
        int n = spec.Length;
        double bw = (isl.Width - 40) / n;
        for (int i = 0; i < n; i++)
        {
            double sv = spec[i];
            double bh = Math.Max(0, (sv - 0.2) / 0.8) * 46;
            if (bh < 1) continue;
            var r = new Rect(isl.X + 20 + i * bw + 1, isl.Bottom - bh, Math.Max(1, bw - 2.5), bh + 4);
            dc.DrawRoundedRectangle(Brush(tint, 0.09 + 0.08 * sv), null, r, 2, 2);
        }

        // Art (click = play/pause).
        var art = new Rect(isl.X + 20, 18, 78, 78);
        double artPulse = Grooving ? 1 + _beat.Beat * 0.03 : 1;
        var artScaled = new Rect(art.X + art.Width * (1 - artPulse) / 2, art.Y + art.Height * (1 - artPulse) / 2, art.Width * artPulse, art.Height * artPulse);
        DrawArt(dc, np, artScaled, 16);
        _hits.Add((art, Hit.Art));

        double tx = art.Right + 16, tw = isl.Right - 90 - tx;
        dc.DrawText(Text(np.Title, 16, Colors.White, UiFontBold, tw), new Point(tx, 24));
        dc.DrawText(Text(np.Artist, 12.5, LightGray, UiFont, tw), new Point(tx, 47));

        // Little chips: source app and live tempo.
        double chipX = tx;
        if (!string.IsNullOrEmpty(np.AppName)) chipX = Chip(dc, np.AppName, chipX, 70, Gray);
        if (_beat.TempoLocked && _beat.Grooving)
            Chip(dc, $"♪ {Math.Round(_beat.Bpm)} BPM", chipX, 70, ArtColor.Mix(tint, Colors.White, 0.3), _beat.Beat);
        if (_beat.Hyped)
            Chip(dc, "\u26A1 DROP", isl.Right - 98, 70, Color.FromRgb(0xFF, 0xB0, 0x40), _beat.Beat);

        // Progress.
        double py = 112;
        var bar = new Rect(isl.X + 22, py, isl.Width - 44, 4);
        var barHit = new Rect(bar.X - 6, py - 9, bar.Width + 12, 22);
        bool overBar = barHit.Contains(_cursor) && np.CanSeek;
        double frac = _scrubbing ? _scrubFrac : np.Progress;
        double bh2 = overBar || _scrubbing ? 6 : 4;
        var barR = new Rect(bar.X, py + 2 - bh2 / 2, bar.Width, bh2);
        dc.DrawRoundedRectangle(Brush(Colors.White, 0.16), null, barR, bh2 / 2, bh2 / 2);
        if (np.Duration > TimeSpan.Zero)
        {
            var fill = new Rect(barR.X, barR.Y, Math.Max(bh2, barR.Width * frac), bh2);
            var grad = new LinearGradientBrush(ArtColor.Mix(tint, Colors.White, 0.25), tint, 0);
            grad.Freeze();
            dc.DrawRoundedRectangle(grad, null, fill, bh2 / 2, bh2 / 2);
            if (overBar || _scrubbing)
                dc.DrawEllipse(Brushes.White, null, new Point(fill.Right, barR.Y + bh2 / 2), 6, 6);
            if (np.CanSeek) _hits.Add((barHit, Hit.Progress));
            var pos = _scrubbing ? TimeSpan.FromSeconds(np.Duration.TotalSeconds * frac) : np.Position;
            dc.DrawText(Text(Fmt(pos), 10, Gray, UiFont), new Point(bar.X, py + 9));
            var rem = Text("-" + Fmt(np.Duration - pos), 10, Gray, UiFont);
            dc.DrawText(rem, new Point(bar.Right - rem.Width, py + 9));
        }

        // Transport.
        double cy = 148;
        Button(dc, Hit.Previous, new Point(Cx - 58, cy), 17, DrawPrevGlyph);
        Button(dc, Hit.PlayPause, new Point(Cx, cy), 21, (d, c, s) => { if (np.IsPlaying) DrawPauseGlyph(d, c, s); else DrawPlayGlyph(d, c, s); }, filled: true);
        Button(dc, Hit.Next, new Point(Cx + 58, cy), 17, DrawNextGlyph);

        // Volume slider (also scroll anywhere on the notch).
        var vol = new Rect(isl.Right - 108, cy - 3, 76, 6);
        var volHit = new Rect(vol.X - 8, cy - 12, vol.Width + 16, 24);
        float v = _volume.Volume;
        bool hotVol = volHit.Contains(_cursor) || _pressHit == Hit.Volume || _t < _volumeShownUntil;
        DrawSpeaker(dc, new Point(vol.X - 14, cy), v, hotVol ? Colors.White : Gray);
        dc.DrawRoundedRectangle(Brush(Colors.White, 0.16), null, vol, 3, 3);
        dc.DrawRoundedRectangle(Brush(hotVol ? Colors.White : LightGray, 1), null, new Rect(vol.X, vol.Y, Math.Max(6, vol.Width * v), vol.Height), 3, 3);
        _hits.Add((volHit, Hit.Volume));

        // Live tempo dots on the left: one lights per beat in the bar.
        if (_beat.Grooving)
        {
            for (int i = 0; i < 4; i++)
            {
                bool on = _beat.BeatCount % 4 == i;
                double rr = on ? 3.4 + _beat.Beat * 1.6 : 2.4;
                dc.DrawEllipse(Brush(on ? tint : Colors.White, on ? 1 : 0.22), null, new Point(isl.X + 30 + i * 12, cy), rr, rr);
            }
        }
    }

    private double Chip(DrawingContext dc, string label, double x, double y, Color color, double pulse = 0)
    {
        var ft = Text(label, 10, color, UiFontBold);
        var r = new Rect(x, y, ft.Width + 14, 18);
        dc.DrawRoundedRectangle(Brush(color, 0.14 + pulse * 0.12), null, r, 9, 9);
        dc.DrawText(ft, new Point(x + 7, y + (18 - ft.Height) / 2));
        return r.Right + 6;
    }

    private void Button(DrawingContext dc, Hit hit, Point c, double radius, Action<DrawingContext, Point, double> glyph, bool filled = false)
    {
        var hitRect = new Rect(c.X - radius - 4, c.Y - radius - 4, (radius + 4) * 2, (radius + 4) * 2);
        _hits.Add((hitRect, hit));
        bool over = hitRect.Contains(_cursor);
        bool pressed = over && _pressHit == hit;
        double s = _press.TryGetValue(hit, out var sp) ? sp.Value : 1;
        if (pressed) s *= 0.88;
        dc.PushTransform(new ScaleTransform(s, s, c.X, c.Y));
        if (filled)
            dc.DrawEllipse(Brush(Colors.White, over ? 1 : 0.94), null, c, radius, radius);
        else if (over)
            dc.DrawEllipse(Brush(Colors.White, 0.12), null, c, radius, radius);
        glyph(dc, c, filled ? -1 : 1);
        dc.Pop();
    }

    // Glyphs as geometry (crisp at any DPI, no icon font needed). size<0 = draw dark on the white button.
    private static void DrawPlayGlyph(DrawingContext dc, Point c, double mode)
    {
        var g = Poly(new Point(c.X - 5, c.Y - 8), new Point(c.X + 9, c.Y), new Point(c.X - 5, c.Y + 8));
        dc.DrawGeometry(mode < 0 ? Brushes.Black : Brushes.White, RoundPen(mode < 0 ? Colors.Black : Colors.White, 2.5), g);
    }

    private static void DrawPauseGlyph(DrawingContext dc, Point c, double mode)
    {
        var b = mode < 0 ? Brushes.Black : Brushes.White;
        dc.DrawRoundedRectangle(b, null, new Rect(c.X - 6.5, c.Y - 8, 4.6, 16), 1.6, 1.6);
        dc.DrawRoundedRectangle(b, null, new Rect(c.X + 1.9, c.Y - 8, 4.6, 16), 1.6, 1.6);
    }

    private static void DrawNextGlyph(DrawingContext dc, Point c, double mode)
    {
        var pen = RoundPen(Colors.White, 2);
        dc.DrawGeometry(Brushes.White, pen, Poly(new Point(c.X - 7, c.Y - 6.5), new Point(c.X + 1, c.Y), new Point(c.X - 7, c.Y + 6.5)));
        dc.DrawGeometry(Brushes.White, pen, Poly(new Point(c.X, c.Y - 6.5), new Point(c.X + 8, c.Y), new Point(c.X, c.Y + 6.5)));
    }

    private static void DrawPrevGlyph(DrawingContext dc, Point c, double mode)
    {
        var pen = RoundPen(Colors.White, 2);
        dc.DrawGeometry(Brushes.White, pen, Poly(new Point(c.X + 7, c.Y - 6.5), new Point(c.X - 1, c.Y), new Point(c.X + 7, c.Y + 6.5)));
        dc.DrawGeometry(Brushes.White, pen, Poly(new Point(c.X, c.Y - 6.5), new Point(c.X - 8, c.Y), new Point(c.X, c.Y + 6.5)));
    }

    private static void DrawSpeaker(DrawingContext dc, Point c, float v, Color color)
    {
        var b = Brush(color, 1);
        dc.DrawGeometry(b, RoundPen(color, 1.2), Poly(new Point(c.X - 6, c.Y - 2.5), new Point(c.X - 3.5, c.Y - 2.5), new Point(c.X, c.Y - 5.5),
            new Point(c.X, c.Y + 5.5), new Point(c.X - 3.5, c.Y + 2.5), new Point(c.X - 6, c.Y + 2.5)));
        var pen = RoundPen(color, 1.3);
        if (v > 0.01) dc.DrawGeometry(null, pen, ArcGeo(c, 3, 0.9));
        if (v > 0.5) dc.DrawGeometry(null, pen, ArcGeo(c, 6, 0.9));
    }

    private static Geometry ArcGeo(Point c, double r, double half)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new Point(c.X + 1 + r * Math.Cos(-half), c.Y + r * Math.Sin(-half)), false, false);
            ctx.ArcTo(new Point(c.X + 1 + r * Math.Cos(half), c.Y + r * Math.Sin(half)), new Size(r, r), 0, false, SweepDirection.Clockwise, true, true);
        }
        g.Freeze();
        return g;
    }

    private static Geometry Poly(params Point[] pts)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(pts[0], true, true);
            for (int i = 1; i < pts.Length; i++) c.LineTo(pts[i], true, true);
        }
        g.Freeze();
        return g;
    }

    private void DrawArt(DrawingContext dc, NowPlaying np, Rect r, double radius)
    {
        var tint = GlowTint;
        // Soft colored shadow under the art.
        for (int k = 3; k >= 1; k--)
            dc.DrawRoundedRectangle(Brush(tint, 0.06 + (Grooving ? _beat.Beat * 0.05 : 0)), null,
                new Rect(r.X - k * 2, r.Y - k * 1.5, r.Width + k * 4, r.Height + k * 4), radius + k * 2, radius + k * 2);
        dc.PushClip(new RectangleGeometry(r, radius, radius));
        if (np.Artwork is BitmapSource img)
        {
            // Uniform-to-fill (YouTube thumbnails are 16:9).
            double s = Math.Max(r.Width / img.Width, r.Height / img.Height);
            double w = img.Width * s, h = img.Height * s;
            dc.DrawImage(img, new Rect(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h));
        }
        else
        {
            var grad = new LinearGradientBrush(ArtColor.Mix(tint, Colors.Black, 0.2), ArtColor.Mix(tint, Colors.Black, 0.75), 45);
            grad.Freeze();
            dc.DrawRectangle(grad, null, r);
            var note = Text("♫", r.Height * 0.42, Color.FromArgb(220, 255, 255, 255), SymbolFont);
            dc.DrawText(note, new Point(r.X + (r.Width - note.Width) / 2, r.Y + (r.Height - note.Height) / 2));
        }
        dc.Pop();
        dc.DrawRoundedRectangle(null, Pen(Colors.White, 0.08, 1), r, radius, radius);
    }

    private void DrawEyes(DrawingContext dc)
    {
        double s = _eyeScale.Value;
        var c = new Point(_eyeX.Value, _eyeY.Value);
        double spread = _eyeSpread.Value;
        var tint = EyeTint;
        var mood = EyeMood;

        bool xf = Math.Abs(_tilt.Value) > 0.001 || _squish > 0.01;
        if (xf)
        {
            // Head-nod sway and a squish on every beat.
            var tg = new TransformGroup();
            tg.Children.Add(new ScaleTransform(1 + _squish * 0.14, 1 - _squish * 0.22, c.X, c.Y));
            tg.Children.Add(new RotateTransform(_tilt.Value * 180 / Math.PI, c.X, c.Y));
            dc.PushTransform(tg);
        }

        var glowBrush = new RadialGradientBrush(Color.FromArgb(150, tint.R, tint.G, tint.B), Color.FromArgb(0, tint.R, tint.G, tint.B));
        glowBrush.Freeze();
        var fill = Brush(tint, 1);
        foreach (double sgn in new[] { -1.0, 1.0 })
        {
            var e = new Point(c.X + sgn * spread / 2, c.Y);
            // Soft glow behind each eye.
            double gr = (mood == Mood.Wide ? 9 : 7) * s;
            dc.DrawEllipse(glowBrush, null, e, gr, gr * 1.15);

            switch (mood)
            {
                case Mood.Closed:
                    dc.DrawGeometry(null, RoundPen(tint, 1.7 * s), Arc(e, 2.2, -0.4, s));
                    break;
                case Mood.Happy:
                    dc.DrawGeometry(null, RoundPen(tint, 1.9 * s), Arc(e, -4.2, 1.6, s));
                    break;
                default:
                    double open = Math.Max(0.12, 1 - _blink);
                    double ew = 5.2 * s, eh = 8.4 * s * open;
                    if (mood == Mood.Wide) { ew = 6.6 * s; eh = 10 * s * open; }
                    var rect = new Rect(e.X - ew / 2, e.Y - eh / 2, ew, eh);
                    dc.DrawRoundedRectangle(fill, null, rect, ew / 2, Math.Min(ew / 2, eh / 2));
                    // Tiny catch-light.
                    if (eh > 4) dc.DrawEllipse(Brush(Colors.White, 0.85), null, new Point(rect.X + ew * 0.32, rect.Y + eh * 0.28), 0.9 * s, 0.9 * s);
                    break;
            }
        }
        if (xf) dc.Pop();
    }

    /// <summary>The ^ / ‿ arc used for happy and closed eyes (same numbers as Notchling).</summary>
    private static Geometry Arc(Point e, double bulge, double yOff, double s)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(new Point(e.X - 3.3 * s, e.Y + yOff), false, false);
            ctx.BezierTo(new Point(e.X - 1.7 * s, e.Y + yOff + bulge * s), new Point(e.X + 1.7 * s, e.Y + yOff + bulge * s),
                new Point(e.X + 3.3 * s, e.Y + yOff), true, true);
        }
        g.Freeze();
        return g;
    }

    private void DrawParticles(DrawingContext dc)
    {
        foreach (var p in _particles)
        {
            double a = Math.Min(1, 2 * (1 - p.Age / p.Life));
            switch (p.Kind)
            {
                case Kind.Note:
                case Kind.Zzz:
                {
                    var col = p.Kind == Kind.Note ? ArtColor.Mix(p.Color, Colors.White, 0.3) : p.Color;
                    var ft = Text(p.Glyph, p.Size, Color.FromArgb((byte)(255 * a), col.R, col.G, col.B), p.Kind == Kind.Note ? SymbolFont : UiFontBold, cache: false);
                    double rot = p.Kind == Kind.Note ? (Math.Sin(p.Age * 5) * 0.35 + p.Spin * 0.2) * 57.3 : 0;
                    dc.PushTransform(new RotateTransform(rot, p.Pos.X, p.Pos.Y));
                    if (p.Kind == Kind.Note)
                    {
                        var halo = new RadialGradientBrush(Color.FromArgb((byte)(90 * a), p.Color.R, p.Color.G, p.Color.B), Color.FromArgb(0, p.Color.R, p.Color.G, p.Color.B));
                        halo.Freeze();
                        dc.DrawEllipse(halo, null, p.Pos, p.Size * 0.8, p.Size * 0.8);
                    }
                    dc.DrawText(ft, new Point(p.Pos.X - ft.Width / 2, p.Pos.Y - ft.Height / 2));
                    dc.Pop();
                    break;
                }
                case Kind.Confetti:
                {
                    var tg = new TransformGroup();
                    tg.Children.Add(new ScaleTransform(1, Math.Abs(Math.Cos(p.Rot * 0.7)) + 0.2));
                    tg.Children.Add(new RotateTransform(p.Rot * 57.3));
                    tg.Children.Add(new TranslateTransform(p.Pos.X, p.Pos.Y));
                    dc.PushTransform(tg);
                    dc.DrawRectangle(Brush(p.Color, a), null, new Rect(-p.Size / 2, -p.Size * 0.35, p.Size, p.Size * 0.7));
                    dc.Pop();
                    break;
                }
            }
        }
    }

    // ---- Helpers -------------------------------------------------------------------------

    private static readonly Color Gray = Color.FromRgb(0x9A, 0x9C, 0xA6);
    private static readonly Color LightGray = Color.FromRgb(0xC9, 0xCB, 0xD3);

    private static SolidColorBrush Brush(Color c, double alpha)
    {
        var b = new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(alpha * 255, 0, 255), c.R, c.G, c.B));
        b.Freeze();
        return b;
    }

    private static Pen Pen(Color c, double alpha, double width)
    {
        var p = new Pen(Brush(c, alpha), width);
        p.Freeze();
        return p;
    }

    private static Pen RoundPen(Color c, double width)
    {
        var p = new Pen(Brush(c, 1), width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        p.Freeze();
        return p;
    }

    private FormattedText Text(string s, double size, Color color, Typeface face, double maxWidth = 0, bool cache = true)
    {
        string key = $"{s}\u0001{size}\u0001{color}\u0001{face.FontFamily}{face.Weight}\u0001{Math.Round(maxWidth)}";
        if (cache && _textCache.TryGetValue(key, out var cached)) return cached;
        if (_textCache.Count > 400) _textCache.Clear();
        double ppd = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var ft = new FormattedText(s ?? "", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, Brush(color, color.A / 255.0), ppd);
        if (maxWidth > 0)
        {
            ft.MaxTextWidth = Math.Max(10, maxWidth);
            ft.MaxLineCount = 1;
            ft.Trimming = TextTrimming.CharacterEllipsis;
        }
        if (cache) _textCache[key] = ft;
        return ft;
    }

    private static string Fmt(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : $"{(int)t.TotalMinutes}:{t.Seconds:00}";
    }
}
