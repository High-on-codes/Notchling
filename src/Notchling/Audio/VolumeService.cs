using System;
using NAudio.CoreAudioApi;

namespace Notchling.Audio;

/// <summary>Master volume of the default output device (scroll on the notch / the player's slider).</summary>
public sealed class VolumeService
{
    private float _cached = -1;
    private long _cachedAt;

    public float Volume
    {
        get
        {
            if (_cached >= 0 && Environment.TickCount64 - _cachedAt < 500) return _cached;
            try
            {
                using var en = new MMDeviceEnumerator();
                using var dev = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                _cached = dev.AudioEndpointVolume.MasterVolumeLevelScalar;
                if (dev.AudioEndpointVolume.Mute) _cached = 0;
            }
            catch { _cached = 0; }
            _cachedAt = Environment.TickCount64;
            return _cached;
        }
        set
        {
            float v = Math.Clamp(value, 0, 1);
            try
            {
                using var en = new MMDeviceEnumerator();
                using var dev = en.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                dev.AudioEndpointVolume.MasterVolumeLevelScalar = v;
                if (dev.AudioEndpointVolume.Mute && v > 0) dev.AudioEndpointVolume.Mute = false;
            }
            catch { }
            _cached = v;
            _cachedAt = Environment.TickCount64;
        }
    }
}
