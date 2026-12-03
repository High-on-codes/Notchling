# Microsoft Store listing for Notchling

Copy each section into the matching field in Partner Center.

---

## Product name
Notchling

## Category
**Music** (secondary: Personalization)

## Short description (shown on smaller cards)
A black notch with glowing eyes that vibes to your music: beats, drops, album art and controls, right at the top of your screen.

## Description
Notchling gives your PC a living notch.

A small black pill sits at the top-center of your screen with two softly glowing eyes. Play music in Spotify, YouTube in your browser, or any media app, and it listens to the actual audio and grooves along.

• Real beat detection: the eyes nod, squish and sway on every beat, and the notch pulses with the bass.
• Vibe mode: eyes closed in a happy ^ ^, opening every couple of bars to look around.
• Drop detection: when the music builds and slams back in, the eyes go wide, the notch bounces, and notes and confetti burst out, followed by a few seconds of rainbow hype.
• Album-art glow: the notch glows in the colors of the current cover.
• Track changes: the cover, title and artist slide in for a few seconds.
• Hover player: hover the notch for album art, a seekable progress bar, previous / play-pause / next, a volume slider and live BPM.
• Stays out of the way: clicks pass through unless you hover it, it never steals focus, and it fades away during fullscreen video and games.
• Show Off Demo: see it dance to a built-in beat, no music needed.

Works with anything that appears in the Windows media controls: Spotify, YouTube and other sites in Chrome, Edge or Firefox, the Media Player app, and more.

Private by design: audio is analyzed in memory only, never recorded, and Notchling makes no network connections.

## What's new in this version
First release on the Microsoft Store.

## Features (Partner Center "Product features", one per line, up to 20)
Reacts to real music with beat and tempo detection
Detects beat drops with a burst of notes and confetti
Glows in colors sampled from the album art
Shows title, artist and album art when the track changes
Hover player with seek, play/pause, previous/next and volume
Works with Spotify, YouTube in any browser and other media apps
Click-through and focus-free, so it never gets in the way
Hides automatically during fullscreen video and games
Show Off Demo mode, no music needed
No accounts, no tracking, no network connections

## Search terms (up to 7)
notch
music visualizer
now playing
desktop widget
media controls
beat visualizer
album art

(Don't use other products' names here, e.g. "dynamic island" or "spotify". Store policy 10.1.3
rejects keywords that are titles of products you don't publish.)

## Privacy policy URL
https://github.com/High-on-codes/Notchling/blob/main/PRIVACY.md

## Website
https://github.com/High-on-codes/Notchling

## Support contact
https://github.com/High-on-codes/Notchling/issues

## Copyright and trademark info
© 2026 noaman. Released under the MIT License.

## System requirements (Partner Center → Properties)
Minimum: Windows 10 version 2004 (build 19041) or later, x64. Speakers or headphones (audio output) recommended.

---

## Submission options → restricted capability justification (runFullTrust)

Partner Center asks why the app uses `runFullTrust`. Paste:

> Notchling is a desktop (Win32/WPF) app packaged with MSIX. It needs full trust to show an always-on-top, click-through overlay window at the top of the screen (layered tool window with WS_EX_TRANSPARENT / WS_EX_NOACTIVATE), to read the system audio output level through WASAPI loopback for beat detection, and to show a notification-area (tray) icon. It does not access the network.

---

## Age rating questionnaire (hints)
No violence, no user-generated content, no online communication, no purchases, no personal data collection, and no location. It should come out as **3+ / Everyone**.

## Pricing
Free (or whatever you like). There are no in-app purchases.

---

## Screenshots (you need at least 1, and 4 or more is best)

These have to be real screenshots from a Windows PC (1920×1080 is ideal). On your PC:

1. Install Notchling and start it.
2. Right-click the tray icon → **Show Off Demo**.
3. Press **Win + Shift + S** (or **Win + PrtScn** for full screen) at these moments:
   - **0–4 s:** the track card with the cover and title
   - **4–8 s:** the music wings with ^ ^ eyes (compact pill)
   - **~11 s:** the drop, with wide eyes, notes and confetti
   - **18–25 s:** the full player (it opens on its own)
4. Also take one with real music playing (Spotify or YouTube) while hovering the notch.

A dark, clean wallpaper makes the black notch and the glow stand out. The screenshots are saved in
**Pictures → Screenshots**.

## Store logos (optional extra)
Partner Center → Store listing → Store logos accepts a 1:1 image. Use
`packaging/store-listing/StoreLogo-1080x1080.png` (or the 300×300 one).
