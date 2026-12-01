# PodBridge

A small Windows tray app that makes AirPods behave more like they do on a Mac.

## Install

Download **PodBridge-win-Setup.exe** from the latest release on the repo's GitHub **Releases** page and run it.
It installs to `%LocalAppData%\PodBridge`, adds a Start menu shortcut and an uninstaller (Settings › Apps), and starts PodBridge.
Your settings and images in `%AppData%\PodBridge` carry over. If you used the old `dist\PodBridge.exe`, quit it first and delete it.

## Updates

PodBridge updates itself. Shortly after it starts, and every 4 hours, it checks GitHub for a newer release and downloads it in the background.
It installs the update (a quick restart) as soon as no AirPods are connected and no PodBridge window is open.
The tray menu shows **Check for Updates**, or **Restart to update to x.y.z** once one is downloaded.

### Publishing a new version

1. Change the code and raise `<Version>` in `PodBridge.csproj` (e.g. 0.4.6 → 0.4.7).
2. Commit and push to `main`.

GitHub Actions (`.github/workflows/release.yml`) builds it, packages it with [Velopack](https://velopack.io) and publishes release `v0.4.7`.
Pushes that don't change `<Version>` don't publish anything. `build.cmd` makes a local test copy in `dist\` that never updates itself.

## What's new in 0.4

- **Frosted glass** behind the popup and the flyout. Toggle it in Settings › General › Appearance.
- **Choose images in Settings › Devices.** Each pair has four slots, each with a preview, Choose… and Remove: **Earbuds**, **Open case**, **Closed case** (new) and **Tray icon**. PodBridge copies your file in and converts it to PNG.
- **Which image shows when:**
  - connected → earbuds
  - case opened nearby, including the Connect card → open case
  - not connected → closed case
- New generic open-case and closed-case drawings are used until you choose your own.

## What's new in 0.3

- **New design** that follows your Windows light/dark setting: an iOS-style popup card, a Control Center-style flyout, battery icons, pill buttons, iOS-style switches and smooth animations.
- **Settings window** (tray menu › Settings…, or the gear in the flyout) with General, Automatic, Nearby Detection, Devices, Advanced and About pages. You no longer need to edit the settings file.
- **Rename pairs** under Settings › Devices. The pair's images folder is renamed with it.
- **Stricter pair setup.** A new pair is only saved after its model has been the clearly strongest broadcast nearby four times, so a stray broadcast can't sneak in.
- **Cleaner tray.** The icon is a monochrome Windows 11-style glyph: outlined when idle, filled when connected. Right-click shows your pairs with a checkmark and battery level; click a pair to connect or disconnect it.
- **App icon** for the exe and windows.

## Setting up your pairs (Pro 3 + Pro 2)

PodBridge adds a pair automatically the first time that pair is **connected to this PC while PodBridge is running**.
It links the pair's Windows Bluetooth name to the model ID it hears over Bluetooth LE.

- **Pro 3:** connect them once after updating. That finishes linking them to their Windows name.
- **Pro 2:** connect them once from Windows Bluetooth settings or Sound settings, with the case open near the PC. PodBridge adds them as "AirPods Pro 2".
- **Each pair needs a different name in Windows.** If both pairs are called "Daniel's AirPods Pro", rename one on your iPhone (Settings › Bluetooth › ⓘ › Name), then remove and re-pair it on the PC.
- To rename a pair, use Settings › Devices.

## Features

| Feature | Notes |
|---|---|
| **"AirPods nearby — Connect?" popup** | Works per pair. If your Pro 3s are connected and you open the Pro 2 case to swap, PodBridge offers the Pro 2s. Signal strength is smoothed over a few seconds, so one strong packet can't trigger it. |
| **Release to iPhone when back in the case** | Once both buds have been in the case for 10 s (`AutoDisconnectSeconds`), PodBridge disconnects them from the PC so your iPhone can take them. |
| **Flyout** | Left-click the tray icon. Each pair gets a card with its image, status, battery rings for left, right and case, and a Connect/Disconnect button. |
| **Desk calibration** | Settings › Nearby Detection › Calibrate… Hold the open case where you sit for 15 s. PodBridge sets the popup threshold 10 dB below your measured desk signal. |
| **Pause on removal** | Same as v0.1, now per pair. |
| **Mic check** | Each time a pair connects, the scan log confirms whether its microphone is disabled. |
| **Low battery** | Also reminds you that your backup pair is set up. |

## Your own images

Choose them in **Settings › Devices**. They're stored in `%AppData%\PodBridge\images\<name>\`:

```
buds.png          earbuds: while connected
case.png          open case: case opened nearby, and on the Connect card
case-closed.png   closed case: while not connected
tray.png          tray icon while this pair is connected (or tray.ico)
open\*.png        optional case-open animation (PNG sequence), played once on the popup
```

PNG files with transparency look best on the dark cards. Animation frames are sorted by name (`open_0001.png`, …), play at `AnimationFps` (default 30), and are scaled to 320 px. Images chosen in Settings apply immediately. If you edit the files directly, restart PodBridge (Settings › Advanced). A Karma turntable of the case lid opening, rendered on a transparent background, will fit right in.

## Things to verify in the scan log

- **inCase column:** with both buds in the open case it should be `1`, and `0` while you're wearing them. Auto-release depends on this bit. If it's wrong, release could misfire or never fire. Send me some log lines and I'll fix the decoding.
- **Left/right battery:** take one bud out of the case and check the numbers aren't swapped.

## Settings

Everything is in the Settings window. The file (Settings › Advanced) holds a few extra values: `PopupMinRssi`, `SnoozeMinutes`, `AutoDisconnectInCase`, `AutoDisconnectSeconds`, `AnimationFps`, `HotkeyLetter`, and the `Devices` list (`DisplayName`, `ModelHex`, `EndpointName`, optional `ImageFolder`).

## Known limits

- Noise-control modes, stem controls and exact-pair identification need Apple's private protocol, which on Windows means a kernel driver. They're not included.
- Two nearby pairs of the *same model* (someone else's) can't be told apart. Calibration helps by requiring them to be close.
