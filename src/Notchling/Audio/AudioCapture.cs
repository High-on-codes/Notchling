using System;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Notchling.Audio;

/// <summary>
/// Listens to whatever Windows is playing (WASAPI loopback on the default output device).
/// Nothing is recorded or stored: each buffer is reduced to an RMS level, a ~140 Hz bass level
/// and a handful of spectrum bands, then thrown away.
/// </summary>
public sealed class AudioCapture : IDisposable
{
    public const int Bands = 24;
    private const int FftSize = 1024;
    private static readonly Guid IeeeFloatSubtype = new("00000003-0000-0010-8000-00aa00389b71");

    private readonly object _gate = new();
    private WasapiLoopbackCapture? _capture;
    private string? _deviceId;
    private Timer? _watchdog;

    // Audio-thread state
    private float _lowpass;
    private float _lpCoeff = 0.018f;
    private readonly float[] _fftRing = new float[FftSize];
    private int _fftPos;
    private readonly float[] _re = new float[FftSize];
    private readonly float[] _im = new float[FftSize];
    private readonly float[] _window = new float[FftSize];
    private int _sampleRate = 48000;

    // Published to the UI thread
    private volatile float _rawLevel;
    private volatile float _rawBass;
    private readonly float[] _bands = new float[Bands];
    private long _lastDataTicks;

    public bool Running => _capture != null;

    /// <summary>RMS of the last buffer, 0 when the output has been silent for a moment.</summary>
    public float RawLevel => Stale ? 0 : _rawLevel;
    public float RawBass => Stale ? 0 : _rawBass;
    private bool Stale => Environment.TickCount64 - Interlocked.Read(ref _lastDataTicks) > 250;

    public AudioCapture()
    {
        for (int i = 0; i < FftSize; i++)
            _window[i] = 0.5f * (1 - MathF.Cos(2 * MathF.PI * i / (FftSize - 1))); // Hann
    }

    public void CopyBands(float[] into)
    {
        bool stale = Stale;
        lock (_bands)
            for (int i = 0; i < Bands && i < into.Length; i++) into[i] = stale ? 0 : _bands[i];
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_capture != null) return;
            try
            {
                using var enumerator = new MMDeviceEnumerator();
                var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                _deviceId = device.ID;
                var cap = new WasapiLoopbackCapture(device);
                _sampleRate = cap.WaveFormat.SampleRate;
                // One-pole low-pass at ~140 Hz (0.018 at 48 kHz, scaled for other rates).
                _lpCoeff = 1 - MathF.Exp(-2 * MathF.PI * 140f / _sampleRate);
                cap.DataAvailable += OnData;
                cap.RecordingStopped += (s, _) => { if (ReferenceEquals(s, _capture)) Restart(); };
                cap.StartRecording();
                _capture = cap;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Notchling: loopback capture unavailable: {ex.Message}");
                _capture = null;
            }
            // Follow the default output device (headphones plugged in, Bluetooth, etc.).
            _watchdog ??= new Timer(_ => CheckDevice(), null, 3000, 3000);
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _watchdog?.Dispose();
            _watchdog = null;
            StopCapture();
        }
    }

    private void StopCapture()
    {
        var cap = _capture;
        _capture = null;
        if (cap == null) return;
        try
        {
            cap.DataAvailable -= OnData;
            cap.StopRecording();
        }
        catch { /* device already gone */ }
        try { cap.Dispose(); } catch { }
    }

    private void Restart()
    {
        ThreadPool.QueueUserWorkItem(_ =>
        {
            lock (_gate)
            {
                if (_watchdog == null) return; // stopped on purpose
                StopCapture();
            }
            Thread.Sleep(500);
            Start();
        });
    }

    private void CheckDevice()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            if (!enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)) return;
            var id = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia).ID;
            if (_capture == null || id != _deviceId) Restart();
        }
        catch { }
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        if (sender is not WasapiLoopbackCapture cap || e.BytesRecorded == 0) return;
        var fmt = cap.WaveFormat;
        int channels = Math.Max(1, fmt.Channels);
        bool isFloat = fmt.Encoding == WaveFormatEncoding.IeeeFloat ||
                       (fmt is WaveFormatExtensible ext && ext.SubFormat == IeeeFloatSubtype);
        int bytesPerSample = fmt.BitsPerSample / 8;
        if (bytesPerSample == 0) return;
        int frameBytes = bytesPerSample * channels;
        int frames = e.BytesRecorded / frameBytes;
        if (frames == 0) return;

        double sum = 0, bassSum = 0;
        float lp = _lowpass;
        var buf = e.Buffer;
        for (int f = 0; f < frames; f++)
        {
            int o = f * frameBytes;
            // Mono mix of the first two channels.
            float x = Sample(buf, o, bytesPerSample, isFloat);
            if (channels > 1) x = 0.5f * (x + Sample(buf, o + bytesPerSample, bytesPerSample, isFloat));
            sum += x * x;
            lp += _lpCoeff * (x - lp);             // kick + bass
            bassSum += lp * lp;
            _fftRing[_fftPos] = x;
            _fftPos = (_fftPos + 1) & (FftSize - 1);
        }
        _lowpass = float.IsFinite(lp) ? lp : 0;
        _rawLevel = (float)Math.Sqrt(sum / frames);
        _rawBass = (float)Math.Sqrt(bassSum / frames);
        Interlocked.Exchange(ref _lastDataTicks, Environment.TickCount64);
        ComputeSpectrum();
    }

    private static float Sample(byte[] b, int o, int bytes, bool isFloat)
    {
        if (isFloat && bytes == 4) return BitConverter.ToSingle(b, o);
        return bytes switch
        {
            2 => BitConverter.ToInt16(b, o) / 32768f,
            3 => ((b[o] << 8 | b[o + 1] << 16 | b[o + 2] << 24) >> 8) / 8388608f,
            4 => BitConverter.ToInt32(b, o) / 2147483648f,
            _ => 0,
        };
    }

    private void ComputeSpectrum()
    {
        for (int i = 0; i < FftSize; i++)
        {
            _re[i] = _fftRing[(_fftPos + i) & (FftSize - 1)] * _window[i];
            _im[i] = 0;
        }
        Fft.Transform(_re, _im);

        // Log-spaced bands from 40 Hz to 16 kHz.
        double binHz = (double)_sampleRate / FftSize;
        lock (_bands)
        {
            for (int b = 0; b < Bands; b++)
            {
                double lo = 40 * Math.Pow(16000.0 / 40, (double)b / Bands);
                double hi = 40 * Math.Pow(16000.0 / 40, (double)(b + 1) / Bands);
                int i0 = Math.Clamp((int)(lo / binHz), 1, FftSize / 2 - 1);
                int i1 = Math.Clamp((int)(hi / binHz), i0 + 1, FftSize / 2);
                double peak = 0;
                for (int i = i0; i < i1; i++)
                    peak = Math.Max(peak, _re[i] * _re[i] + _im[i] * _im[i]);
                // Magnitude in dB, mapped -60..0 dB to 0..1, with a gentle tilt so highs show up.
                double mag = Math.Sqrt(peak) / (FftSize / 4.0);
                double db = 20 * Math.Log10(mag + 1e-9) + b * 0.6;
                _bands[b] = (float)Math.Clamp((db + 60) / 60, 0, 1);
            }
        }
    }

    public void Dispose() => Stop();
}

/// <summary>Small in-place radix-2 FFT.</summary>
internal static class Fft
{
    public static void Transform(float[] re, float[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = -2 * Math.PI / len;
            float wr = (float)Math.Cos(ang), wi = (float)Math.Sin(ang);
            for (int i = 0; i < n; i += len)
            {
                float cr = 1, ci = 0;
                for (int k = 0; k < len / 2; k++)
                {
                    int a = i + k, b = a + len / 2;
                    float tr = re[b] * cr - im[b] * ci;
                    float ti = re[b] * ci + im[b] * cr;
                    re[b] = re[a] - tr; im[b] = im[a] - ti;
                    re[a] += tr; im[a] += ti;
                    float ncr = cr * wr - ci * wi;
                    ci = cr * wi + ci * wr;
                    cr = ncr;
                }
            }
        }
    }
}
