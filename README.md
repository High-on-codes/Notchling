<p align="center"><img src="docs/icon.png" width="96" alt="Notchling icon"></p>

<h1 align="center">Notchling</h1>

<p align="center"><b>A living, music-reactive notch for Windows.</b><br>
A little black island at the top of your screen that vibes to whatever you're playing.</p>

<p align="center"><img src="docs/preview.svg" alt="Notchling states: at rest, music wings, hover player" width="820"></p>

## ⬇️ Download and run

1. **[Download Notchling.exe](https://github.com/High-on-codes/Notchling/releases/latest/download/Notchling.exe)** (about 80 MB, a single file with nothing to install).
2. If your browser says the file *isn't commonly downloaded* or *may be dangerous*, choose **Keep**
   (in Chrome or Edge: open the downloads list, click **⋯**, then **Keep**).
3. Double-click **Notchling.exe**. Windows will show a blue **"Windows protected your PC"** box.
   **Click "More info"**, then click **"Run anyway"**:

   <img src="docs/smartscreen.svg" alt="Windows protected your PC: click More info, then Run anyway" width="640">

4. The notch appears at the top of your screen and a tray icon shows up. Play some music! 🎶

> **Why the warning?** Notchling is a new, free app that isn't signed with a paid certificate, so
> Windows doesn't recognise it yet. It's open source: everything it does is in this repo, and it
> never sends anything over the internet. You only need to click through once.

<details>
<summary><b>Install with one line instead (no warnings)</b></summary>

Press the **Windows key**, type **`powershell`**, press **Enter**, then paste this line
(right-click pastes) and press **Enter**:

```powershell
irm https://raw.githubusercontent.com/High-on-codes/Notchling/main/install.ps1 | iex
```

It downloads the latest version into `%LOCALAPPDATA%\Notchling`, adds it to the Start menu and starts
it. Run it again any time to update. [Read the script](install.ps1) first if you like; it's about 40 lines.
</details>

<details>
<summary><b>Uninstall</b></summary>

Right-click the Notchling tray icon, untick **Open at Login** if it's on, and click **Quit Notchling**.
Then delete the folder `%LOCALAPPDATA%\Notchling` (paste that into the File Explorer address bar) and
the Notchling shortcut in the Start menu.
</details>

Notchling sits at the top-center of your screen as a small black pill with two softly glowing eyes.
When music plays (Spotify, YouTube or any site in your browser, the Media Player app, anything that
shows up in the Windows volume flyout), it **listens to the actual audio** and grooves along:

- **Beat detection.** Bass onsets are found with a ~140 Hz low-pass filter and an adaptive threshold, and the tempo comes from the median beat interval. On every beat the eyes nod and squish, the pill pulses, and the eyes sway left and right on alternating beats.
- **Vibe eyes.** Most of the time the eyes are closed in a happy `^ ^`, opening every couple of bars to look around.
- **Notes and shockwaves.** Little ♪ ♫ float out of the notch on strong beats, with a ring rippling outward.
- **Drop detection.** When the music goes quiet and then slams back within ~3 s, the eyes go wide, the notch bounces and shakes, and notes and confetti burst out. That's followed by ~6 s of **hype**: the glow shifts through the rainbow and every beat throws notes.
- **Album-art glow.** The halo, eyes, notes and equalizer take their color from the current cover.
- **Live spectrum.** The equalizer bars and the player's background visualizer come from a real FFT of the audio.
- **Track changes.** The notch expands for a few seconds to show the cover, title, artist and source app.
- **Hover player.** Hover the notch to get album art, title and artist, a **seekable** progress bar (click or drag), previous / play-pause / next, a volume slider, live BPM and a beat counter. Click the cover to play or pause, and scroll anywhere on the notch to change the volume.
- **Gets out of the way.** It's click-through unless you hover it, never steals focus, has no taskbar entry, and fades away when a fullscreen video or game is in front.
- **Falls asleep.** After two idle minutes the eyes close and a little *z* drifts up.
- Everything moves on springs.

## Requirements

- Windows 10 (version 2004 / build 19041) or later, or Windows 11, x64
- To build: the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

## Build and run from source

```bash
git clone https://github.com/High-on-codes/Notchling.git
cd Notchling
dotnet build -c Release
dotnet run --project src/Notchling -c Release
```

### Publish a single-file .exe

```bash
dotnet publish src/Notchling/Notchling.csproj -c Release -r win-x64 -p:PublishSingleFile=true --self-contained -o publish
```

This gives you `publish/Notchling.exe` (~80 MB, with the .NET runtime included, so it runs on any
Windows 10/11 x64 PC without installing anything).

## Using it

| Do this | What happens |
| --- | --- |
| Play music anywhere | Wings appear: a note on the left, a live EQ on the right, and grooving eyes |
| Change tracks | The notch shows the cover, title and artist for ~4 s |
| Hover the notch | It opens into the player |
| Click ⏮ ⏯ ⏭ or the cover | Controls whatever is playing |
| Click or drag the progress bar | Seeks (if the app allows seeking) |
| Scroll over the notch, or drag the slider | Changes the system volume |
| Tray → **Show Off Demo** | A simulated 124 BPM track with a build-up and a drop, no music needed |
| Tray → **Hide Notch** (or left-click the tray icon) | Hides or shows the notch |
| Tray → **Open at Login** | Starts Notchling when you sign in (stored under `HKCU\…\Run`) |
| Tray → **Quit Notchling** | Bye 👋 |

## How it works

| Piece | File | Notes |
| --- | --- | --- |
| Media info and controls | `Media/MediaService.cs` | `GlobalSystemMediaTransportControlsSessionManager` (Windows.Media.Control). Prefers the session that is actually playing and polls once a second as a safety net for apps that don't fire events |
| Album-art color | `Media/ArtColor.cs` | Saturation-weighted average of a 24×24 downscale, pushed bright and vivid |
| Audio levels | `Audio/AudioCapture.cs` | NAudio `WasapiLoopbackCapture` on the default output (it follows device changes). Per buffer it computes RMS, a one-pole ~140 Hz low-pass bass level, and a 1024-point FFT into 24 log-spaced bands. Nothing is recorded or stored |
| Groove | `Audio/BeatEngine.cs` | Beat when `bass > bassAvg·1.3 + 0.04` with a min gap of `max(0.24 s, period·0.55)`. Tempo is the median of the last 10 intervals. Drop when `energy > 0.3`, `energy > 2×` the quietest of the last 3 s, `energy > longEnergy·1.35`, after 6 s of listening, with a 10 s cooldown |
| The notch | `UI/IslandView.cs` | Drawn by hand every frame with `DrawingContext`. Size, eyes, tilt, bounce and button presses are all springs |
| Overlay window | `UI/NotchWindow.cs` | `WS_EX_TOOLWINDOW \| WS_EX_LAYERED \| WS_EX_NOACTIVATE \| WS_EX_TRANSPARENT`. Topmost is re-asserted every 2 s |
| Input | `Interop/Native.cs` | **Polled**, not event-driven: `GetCursorPos` + `GetAsyncKeyState`. Click-through is switched off only while the cursor is over the island. This stays reliable for overlay windows that don't get focus |

## Privacy

Notchling reads the system audio mix only to measure loudness and frequency bands in memory. It never
records, saves or sends audio, and it makes no network requests at all.

## Troubleshooting

- **Notch shows the track but the eyes don't groove.** The loopback capture listens to the *default*
  output device. If your music goes to a different device (for example per-app output routing), set
  that device as the default.
- **No track info for an app.** That app doesn't publish to the Windows media controls. If it doesn't
  show up in the volume flyout's media panel, Notchling can't see it either. In VLC, enable
  *Preferences → Interface → Windows Media Transport Controls*.
- **Spotify's seek and volume.** Seeking works when the app reports it as allowed, and volume is the
  system master volume.

## Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org).

- Committers and reviewers: [High-on-codes](https://github.com/High-on-codes)
- Approvers: [High-on-codes](https://github.com/High-on-codes)

Every release is built from this repository's source by GitHub Actions on GitHub-hosted runners.
Each signing request is approved by hand.

**Privacy policy:** This program will not transfer any information to other networked systems
unless specifically requested by the user or the person installing or operating it.

## Credits

This is the Windows version of **Notchling**, which started as a living-notch app for macOS. The beat,
tempo and drop detection and the eye behaviour come from the Mac version. Notchling for Windows was
called **WinNotch** until v1.0.1. Old links redirect here, and updating replaces an old WinNotch install.

## License

[MIT](LICENSE)
