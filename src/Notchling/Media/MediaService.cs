using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;

namespace Notchling.Media;

/// <summary>What's playing right now, as far as the notch cares.</summary>
public sealed class NowPlaying
{
    public string Title { get; init; } = "";
    public string Artist { get; init; } = "";
    public string AppName { get; init; } = "";
    public bool IsPlaying { get; set; }
    public TimeSpan Duration { get; init; }
    public TimeSpan PositionAtStamp { get; set; }
    public DateTimeOffset Stamp { get; set; } = DateTimeOffset.Now;
    public BitmapSource? Artwork { get; set; }
    public Color? Tint { get; set; }
    public bool CanSeek { get; init; }
    public string Key => $"{AppName}|{Title}|{Artist}";

    public TimeSpan Position
    {
        get
        {
            var p = PositionAtStamp;
            if (IsPlaying) p += DateTimeOffset.Now - Stamp;
            if (p < TimeSpan.Zero) p = TimeSpan.Zero;
            return Duration > TimeSpan.Zero && p > Duration ? Duration : p;
        }
    }

    public double Progress => Duration.TotalSeconds > 0 ? Position.TotalSeconds / Duration.TotalSeconds : 0;
}

/// <summary>
/// Windows' System Media Transport Controls: the same source the volume flyout uses, so it sees
/// Spotify, YouTube/any site in Chrome/Edge/Firefox, the Media Player app, VLC (with SMTC on) and more.
/// </summary>
public sealed class MediaService
{
    private readonly Dispatcher _ui;
    private GlobalSystemMediaTransportControlsSessionManager? _mgr;
    private GlobalSystemMediaTransportControlsSession? _session;
    private bool _refreshing, _again;
    private string _artKey = "";
    private BitmapSource? _art;
    private Color? _artTint;
    private int _artAttempts;
    private DispatcherTimer? _poll;

    public NowPlaying? Current => Demo ?? _real;
    private NowPlaying? _real;

    /// <summary>Set by demo mode; takes priority over the real session.</summary>
    public NowPlaying? Demo { get; set; }

    /// <summary>Raised on the UI thread when a different track starts.</summary>
    public event Action<NowPlaying>? TrackChanged;

    public MediaService(Dispatcher ui) => _ui = ui;

    public async Task StartAsync()
    {
        try
        {
            _mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _mgr.CurrentSessionChanged += (_, _) => Kick();
            _mgr.SessionsChanged += (_, _) => Kick();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Notchling: media controls unavailable: {ex.Message}");
        }
        // Events are the fast path; a gentle poll is the safety net (some apps never fire them).
        _poll = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Kick(), _ui);
        _poll.Start();
        await RefreshAsync();
    }

    private void Kick() => _ui.InvokeAsync(async () => await RefreshAsync());

    private async Task RefreshAsync()
    {
        if (_mgr == null) return;
        if (_refreshing) { _again = true; return; }
        _refreshing = true;
        try
        {
            do
            {
                _again = false;
                await RefreshOnce();
            } while (_again);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Notchling: media refresh failed: {ex.Message}");
        }
        finally { _refreshing = false; }
    }

    private async Task RefreshOnce()
    {
        var session = PickSession();
        if (!ReferenceEquals(session, _session))
        {
            if (_session != null)
            {
                _session.MediaPropertiesChanged -= OnSessionEvent;
                _session.PlaybackInfoChanged -= OnSessionEvent;
                _session.TimelinePropertiesChanged -= OnSessionEvent;
            }
            _session = session;
            if (_session != null)
            {
                _session.MediaPropertiesChanged += OnSessionEvent;
                _session.PlaybackInfoChanged += OnSessionEvent;
                _session.TimelinePropertiesChanged += OnSessionEvent;
            }
        }
        if (_session == null) { _real = null; return; }

        var props = await _session.TryGetMediaPropertiesAsync();
        var playback = _session.GetPlaybackInfo();
        var timeline = _session.GetTimelineProperties();
        if (props == null || (string.IsNullOrWhiteSpace(props.Title) && string.IsNullOrWhiteSpace(props.Artist)))
        {
            _real = null;
            return;
        }

        var duration = timeline.EndTime - timeline.StartTime;
        var np = new NowPlaying
        {
            Title = props.Title ?? "",
            Artist = string.IsNullOrWhiteSpace(props.Artist) ? props.AlbumArtist ?? "" : props.Artist,
            AppName = FriendlyAppName(_session.SourceAppUserModelId),
            IsPlaying = playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
            Duration = duration > TimeSpan.Zero ? duration : TimeSpan.Zero,
            PositionAtStamp = timeline.Position - timeline.StartTime,
            Stamp = timeline.LastUpdatedTime.Year > 2000 ? timeline.LastUpdatedTime : DateTimeOffset.Now,
            CanSeek = playback.Controls.IsPlaybackPositionEnabled,
        };

        bool newTrack = np.Key != _artKey;
        if (newTrack)
        {
            _artKey = np.Key;
            _art = null;
            _artTint = null;
            _artAttempts = 0;
        }
        // Thumbnails often show up a moment after the title, so keep trying for a few refreshes.
        if (_art == null && props.Thumbnail != null && _artAttempts < 4)
        {
            _artAttempts++;
            var key = np.Key;
            var img = await LoadThumbnail(props.Thumbnail);
            if (img != null && key == _artKey)
            {
                _art = img;
                _artTint = ArtColor.GlowColor(img);
            }
        }
        np.Artwork = _art;
        np.Tint = _artTint;
        _real = np;
        if (newTrack && Demo == null) TrackChanged?.Invoke(np);
    }

    private static async Task<BitmapSource?> LoadThumbnail(Windows.Storage.Streams.IRandomAccessStreamReference thumb)
    {
        try
        {
            using var ras = await thumb.OpenReadAsync();
            using var s = ras.AsStreamForRead();
            var ms = new MemoryStream();
            await s.CopyToAsync(ms);
            if (ms.Length == 0) return null;
            ms.Position = 0;
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.DecodePixelWidth = 300;
            img.StreamSource = ms;
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Notchling: artwork failed: {ex.Message}");
            return null;
        }
    }

    private void OnSessionEvent(GlobalSystemMediaTransportControlsSession s, object e) => Kick();

    /// <summary>Prefer whatever is actually playing; otherwise Windows' idea of "current".</summary>
    private GlobalSystemMediaTransportControlsSession? PickSession()
    {
        if (_mgr == null) return null;
        try
        {
            var sessions = _mgr.GetSessions();
            var playing = sessions.FirstOrDefault(x =>
                x.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing);
            if (playing != null)
            {
                // Stick with the current one if it's also playing, so two tabs don't fight.
                if (_session != null && sessions.Contains(_session) &&
                    _session.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                    return _session;
                return playing;
            }
            return _mgr.GetCurrentSession() ?? sessions.FirstOrDefault();
        }
        catch { return null; }
    }

    // ---- Controls -------------------------------------------------------------------------

    public async void PlayPause()
    {
        var cur = Current;
        if (cur == null) return;
        if (Demo != null) { Demo.PositionAtStamp = Demo.Position; Demo.Stamp = DateTimeOffset.Now; Demo.IsPlaying = !Demo.IsPlaying; return; }
        // Optimistic: flip the icon now, the real state follows a moment later.
        cur.PositionAtStamp = cur.Position;
        cur.Stamp = DateTimeOffset.Now;
        cur.IsPlaying = !cur.IsPlaying;
        if (_session != null) await Try(() => _session.TryTogglePlayPauseAsync().AsTask());
        Kick();
    }

    public async void Next()
    {
        if (Demo != null || _session == null) return;
        await Try(() => _session.TrySkipNextAsync().AsTask());
        Kick();
    }

    public async void Previous()
    {
        if (Demo != null || _session == null) return;
        await Try(() => _session.TrySkipPreviousAsync().AsTask());
        Kick();
    }

    public async void Seek(double fraction)
    {
        var cur = Current;
        if (cur == null || cur.Duration <= TimeSpan.Zero) return;
        var target = TimeSpan.FromSeconds(cur.Duration.TotalSeconds * Math.Clamp(fraction, 0, 1));
        cur.PositionAtStamp = target;
        cur.Stamp = DateTimeOffset.Now;
        if (Demo != null || _session == null) return;
        var start = _session.GetTimelineProperties().StartTime;
        await Try(() => _session.TryChangePlaybackPositionAsync((start + target).Ticks).AsTask());
        Kick();
    }

    private static async Task Try(Func<Task> action)
    {
        try { await action(); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine($"Notchling: control failed: {ex.Message}"); }
    }

    private static string FriendlyAppName(string aumid)
    {
        var a = (aumid ?? "").ToLowerInvariant();
        if (a.Contains("spotify")) return "Spotify";
        if (a.Contains("chrome")) return "Chrome";
        if (a.Contains("msedge") || a.Contains("edge")) return "Edge";
        if (a.Contains("firefox") || a.Contains("308046b0af4a39cb")) return "Firefox";
        if (a.Contains("opera")) return "Opera";
        if (a.Contains("brave")) return "Brave";
        if (a.Contains("zunemusic") || a.Contains("media player")) return "Media Player";
        if (a.Contains("vlc")) return "VLC";
        if (a.Contains("applemusic") || a.Contains("itunes")) return "Apple Music";
        if (a.Contains("tidal")) return "TIDAL";
        if (a.Contains("deezer")) return "Deezer";
        if (a.Contains("amazon")) return "Amazon Music";
        if (a.Contains("foobar")) return "foobar2000";
        if (a.Contains("musicbee")) return "MusicBee";
        if (string.IsNullOrEmpty(a)) return "";
        // "Something.exe" or "Publisher.App_hash!App" -> "Something" / "App"
        var name = aumid!;
        int bang = name.LastIndexOf('!');
        if (bang >= 0) name = name[(bang + 1)..];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        name = Path.GetFileName(name);
        return name.Length > 18 ? name[..18] : name;
    }
}
