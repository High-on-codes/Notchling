using System;
using System.Collections.Generic;
using System.Linq;

namespace Notchling.Audio;

/// <summary>
/// Turns raw loudness into a groove: beats (bass onsets), a tempo estimate and beat drops.
/// Ported from Notchling's AudioTap. Call <see cref="Update"/> once per frame on the UI thread.
/// </summary>
public sealed class BeatEngine
{
    private readonly AudioCapture _capture;

    public float Level { get; private set; }        // smoothed loudness 0..1
    public float Beat { get; private set; }         // 1 on a beat, decays
    public float Bass { get; private set; }         // smoothed low end 0..1
    public int BeatCount { get; private set; }      // increments on each beat
    public double Period { get; private set; } = 0.5; // seconds per beat
    public double Phase { get; private set; }       // 0..1 through the current beat
    public float Energy { get; private set; }       // short-term loudness (~0.3 s)
    public float DropPulse { get; private set; }    // 1 right after a drop, decays
    public int DropCount { get; private set; }
    public float BeatStrength { get; private set; } // how far above average the last beat was
    public bool Hyped => _clock < _hypeUntil;
    public double Bpm => 60.0 / Math.Max(0.25, Period);
    /// <summary>True once we've heard enough beats to trust the tempo.</summary>
    public bool TempoLocked => _intervals.Count >= 4;

    /// <summary>Something to groove to: real audio or the simulated demo beat.</summary>
    public bool Grooving => (_capture.Running || SimulatedBpm != null) && Energy > 0.08f;

    public float[] Spectrum { get; } = new float[AudioCapture.Bands];
    private readonly float[] _rawBands = new float[AudioCapture.Bands];

    /// <summary>Demo mode: synthesize a steady kick at this tempo instead of listening.</summary>
    public double? SimulatedBpm { get; set; }

    private float _average, _bassAvg, _longEnergy;
    private double _clock, _lastBeat = -10, _lastDrop = -100, _hypeUntil;
    private readonly List<double> _intervals = new();
    private double _simNextBeat;
    private double? _simDropAt;
    private double _listened, _sampleTimer;
    private readonly Queue<float> _recent = new();
    private readonly Random _rng = new();

    public BeatEngine(AudioCapture capture) => _capture = capture;

    public void Update(float dt)
    {
        _clock += dt;
        float lvlIn, bassIn;
        if (SimulatedBpm is double bpm)
        {
            // Synthetic kick drum: a sharp transient on every beat over a steady bed.
            double p = 60 / bpm;
            // Schedule from the previous beat, not from "now", so frame timing doesn't slow the tempo.
            if (_clock >= _simNextBeat)
            {
                _simNextBeat += p;
                if (_simNextBeat <= _clock) _simNextBeat = _clock + p; // fell far behind (e.g. first beat)
            }
            float since = (float)(p - (_simNextBeat - _clock));
            float kick = MathF.Exp(-since * 14);
            bool building = _simDropAt is double d1 && _clock < d1 && _clock > d1 - 3;
            bool dropped = _simDropAt is double d2 && _clock >= d2;
            float quiet = building ? 0.35f : 1;
            float boost = dropped ? 1.6f : 1;
            lvlIn = (0.32f + 0.4f * kick) * quiet * boost;
            bassIn = (0.15f + 0.75f * kick) * quiet * boost;
            for (int i = 0; i < _rawBands.Length; i++)
            {
                float f = (float)i / _rawBands.Length;
                float shape = 0.85f - f * 0.45f + 0.15f * MathF.Sin((float)_clock * (3 + i) + i);
                float punch = kick * (1 - f) * 0.5f;
                _rawBands[i] = Math.Clamp((shape * 0.55f + punch + (float)_rng.NextDouble() * 0.12f) * quiet * (dropped ? 1.25f : 1), 0, 1);
            }
            if (_simDropAt is double d3 && _clock > d3 + 8) _simDropAt = null;
        }
        else if (_capture.Running)
        {
            lvlIn = MathF.Min(1, _capture.RawLevel * 4.5f);
            bassIn = MathF.Min(1, _capture.RawBass * 7f);
            _capture.CopyBands(_rawBands);
        }
        else
        {
            Level += (0 - Level) * MathF.Min(1, dt * 6);
            Bass += (0 - Bass) * MathF.Min(1, dt * 6);
            Energy += (0 - Energy) * MathF.Min(1, dt * 3);
            Beat = MathF.Max(0, Beat - dt * 4);
            DropPulse = MathF.Max(0, DropPulse - dt * 1.5f);
            for (int i = 0; i < Spectrum.Length; i++) Spectrum[i] *= 0.85f;
            return;
        }

        // Spectrum: fast attack, slow fall, like a real meter.
        for (int i = 0; i < Spectrum.Length; i++)
        {
            float v = _rawBands[i];
            Spectrum[i] += (v - Spectrum[i]) * MathF.Min(1, dt * (v > Spectrum[i] ? 28 : 7));
        }

        Level += (lvlIn - Level) * MathF.Min(1, dt * (lvlIn > Level ? 30 : 8));
        Bass += (bassIn - Bass) * MathF.Min(1, dt * (bassIn > Bass ? 40 : 10));
        _average += (Level - _average) * MathF.Min(1, dt * 1.5f);
        _bassAvg += (Bass - _bassAvg) * MathF.Min(1, dt * 2.2f);

        // Beats: a bass onset well above the recent bass average.
        double sinceBeat = _clock - _lastBeat;
        double minGap = Math.Max(0.24, Period * 0.55);
        if (Bass > _bassAvg * 1.3f + 0.04f && sinceBeat > minGap)
        {
            if (sinceBeat < 1.2)
            {
                _intervals.Add(sinceBeat);
                if (_intervals.Count > 10) _intervals.RemoveAt(0);
                // Trimmed mean (middle half): robust like a median, but doesn't snap to whole frames.
                var sorted = _intervals.OrderBy(x => x).ToList();
                int drop = sorted.Count / 4;
                Period = sorted.Skip(drop).Take(Math.Max(1, sorted.Count - 2 * drop)).Average();
            }
            BeatStrength = Math.Clamp((Bass - _bassAvg) / MathF.Max(0.05f, _bassAvg), 0, 3);
            _lastBeat = _clock;
            BeatCount++;
            Beat = 1;
            Phase = 0;
        }
        else
        {
            Phase = Math.Min(1, Phase + dt / Math.Max(Period, 0.25));
        }
        Beat = MathF.Max(0, Beat - dt * 5);

        // Drops: short-term energy suddenly far above the longer-term average.
        Energy += (Level - Energy) * MathF.Min(1, dt * 4);
        _longEnergy += (Level - _longEnergy) * MathF.Min(1, dt * 0.3f);
        _listened += dt;
        _sampleTimer += dt;
        if (_sampleTimer > 0.1)
        {
            _sampleTimer = 0;
            _recent.Enqueue(Energy);
            if (_recent.Count > 30) _recent.Dequeue(); // last ~3 s
        }
        float quietest = _recent.Count > 0 ? _recent.Min() : Energy;
        // A drop = a real quiet -> loud swing within ~3 s, after we've heard enough to judge.
        if (_listened > 6 && Energy > 0.3f && Energy > quietest * 2.0f && Energy > _longEnergy * 1.35f
            && _clock - _lastDrop > 10)
        {
            _lastDrop = _clock;
            DropCount++;
            DropPulse = 1;
            _hypeUntil = _clock + 6;
        }
        DropPulse = MathF.Max(0, DropPulse - dt * 1.5f);
    }

    /// <summary>Demo: go quiet for 3 s then slam into a drop.</summary>
    public void SimulateDrop(double inSeconds = 3) => _simDropAt = _clock + inSeconds;

    /// <summary>Forget listening history, e.g. when a new track starts.</summary>
    public void ResetListening()
    {
        _listened = 0;
        _recent.Clear();
        _intervals.Clear();
    }
}
