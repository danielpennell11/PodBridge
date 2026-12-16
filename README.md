# PodBridge

A small Windows tray app that makes AirPods behave more like they do on a Mac: a "Connect?" card when you open the case nearby, battery levels, automatic pause when you take a bud out, and handing the AirPods back to your iPhone when you put them away.

## What you need

- 64-bit Windows 10 (version 2004 or later) or Windows 11 on an Intel or AMD PC. Windows on ARM (Snapdragon, Surface Pro X) isn't supported.
- A Bluetooth adapter that supports Bluetooth LE. Almost all laptops have one; some old USB dongles don't.
- AirPods already paired with the PC in Windows Settings › Bluetooth & devices.
- Microsoft's .NET 10 Desktop Runtime. Setup installs it for you if it's missing.

## Install

1. Open the [latest release](../../releases/latest) and download **PodBridge-win-Setup.exe**.
2. Run it. Windows will probably show **"Windows protected your PC"**. That's because PodBridge isn't code-signed (signing certificates cost hundreds a year), not because anything was found. Click **More info**, then **Run anyway**.
3. PodBridge starts and appears in the system tray (click **^** next to the clock if you don't see it). It's added to the Start menu, and you can uninstall it from Settings › Apps like any other app.

## Getting started

Connect your AirPods to the PC once (Windows Settings › Bluetooth, or the Quick Settings panel) while PodBridge is running. PodBridge recognises them as Apple AirPods, adds them, and shows a "Set up and ready to use" card. Their name doesn't matter.

After that:

- **Open the case near the PC** and a card offers to connect them.
- **Left-click the tray icon** for battery levels and a Connect/Disconnect button.
- **Right-click the tray icon** for Settings, the scan log and updates.
- **Ctrl+Alt+A** connects or disconnects. If another app already uses that shortcut, PodBridge tells you; pick another letter in Settings › General.

Have more than one pair? Connect each one once. PodBridge can tell different *models* apart (say Pro 2 and Pro 3), but not two pairs of the same model.

## Features

| Feature | Notes |
|---|---|
| **"AirPods nearby — Connect?" card** | Works per pair. If one pair is connected and you open another pair's case, PodBridge offers the other pair. Signal strength is smoothed over a few seconds, so one strong packet can't trigger it. Cards that ask you something only appear while you're at the PC (unlocked, and you've used it in the last couple of minutes or something is playing), so they don't pop up all night if you sleep with your AirPods in. |
| **Release to iPhone when back in the case** | Once both buds have been in the case for 10 s, PodBridge disconnects them from the PC so your iPhone can take them. It only does this when the buds report they're charging in the case, so if your model reports things differently it simply won't fire. Turn it off in Settings › Automatic. |
| **Sound follows your AirPods** | When a pair connects, Windows' sound output switches to it, and back to your previous speakers when it disconnects. Turn off in Settings › Automatic. |
| **Pause on removal** | Take a bud out and whatever's playing pauses; it resumes when they're back in. Settings › Automatic › **Pause when** can wait until both are out instead. |
| **When you start playing** | Settings › Automatic: when a player starts on the PC, do nothing, **Ask** (show the Connect card) or **Connect** automatically if your AirPods are in your ears. |
| **Flyout** | Left-click the tray icon. Each pair gets a card with its image, status, battery for left, right and case, and a Connect/Disconnect button. |
| **Desk calibration** | Settings › Nearby Detection › Calibrate… Hold the open case where you sit for 15 s, so the Connect card only appears when the case is that close. |
| **Low battery card** | Warns you when a pair runs low and offers to switch to your other pair. |
| **Mic check** | Each time a pair connects, the scan log says whether its microphone (hands-free mode) is off, which keeps music at full quality. |
| **Moved to iPhone** | If your iPhone takes the AirPods while they're still in your ears, a card says so with **Bring Back** to move them to the PC again. Turn off in Settings › General. |
| **Switch pairs** | With one pair connected, pick another in the tray menu or flyout (**Switch**) and PodBridge connects it, then lets go of the first. |
| **Battery on the tray icon** | While connected, the tray icon shows the lower bud's battery: green when charging, red when low. Settings › General picks the look (Ring, Bar, Number, or Low, a dot only when it's low or charging) or turns it off. |
| **Battery history** | Settings › Devices graphs left, right and case battery over the last 24 hours or 7 days, and estimates how long each AirPod lasts per charge. Readings are kept for two weeks. |
| **Light and dark** | Follows your Windows theme, or pick Light or Dark in Settings › General. Optional frosted glass. |

## Updates

PodBridge updates itself. Shortly after it starts, and every 4 hours, it checks for a new release and downloads it in the background. It installs the update (a quick restart) when no AirPods are connected and no PodBridge window is open. To check right away, use **Check Now** in Settings › About (or **Check for Updates** in the tray menu); once an update is downloaded it offers **Restart to Update**.

Prefer to update yourself? Turn off **Update automatically** in Settings › About. PodBridge then never downloads or installs anything on its own; it just lets you know once when a new version is out, and **Update and Restart** in Settings › About (or the tray menu) installs it.

## Images

PodBridge comes with minimal line-drawing images for every model: AirPods (1st–4th generation), AirPods Pro (1st–3rd generation) and AirPods Max. They're picked automatically from the model your AirPods report.

### Your own images

Choose them in **Settings › Devices** to replace the built-in ones (**Reset** brings those back). Each pair has slots for **Earbuds**, **Open case**, **Closed case** and **Tray icon**. They're stored in `%AppData%\PodBridge\images\<name>\`:

```
buds.png          earbuds: while connected
case.png          open case: case opened nearby, and on the Connect card
case-closed.png   closed case: while not connected
tray.png          tray icon while this pair is connected (or tray.ico)
open\*.png        optional case-open animation (PNG sequence), played once on the popup
```

PNG files with transparency look best. Animation frames are sorted by name (`open_0001.png`, …), play at 30 fps, and are scaled to 320 px. If you edit the files directly instead of using Settings, restart PodBridge (Settings › Advanced).

## Troubleshooting

- **My AirPods aren't added.** Make sure they're paired in Windows and actually connected while PodBridge is running. Right-click the tray icon › Scan Log… shows what PodBridge sees.
- **The Connect card never appears, or appears from too far away.** Use Settings › Nearby Detection › Calibrate…, or move the Popup distance slider. If PodBridge never sees your AirPods at all, your adapter may need active scanning: Settings › Advanced › Settings file, set `"ActiveScanning": true`, save, then Restart.
- **Left/right battery look swapped, or release-to-iPhone misbehaves.** Turn off release in Settings › Automatic and open an issue on GitHub with a few lines from the scan log.
- **Reporting a problem:** Settings › Advanced › **Copy diagnostics** copies a report (versions, Bluetooth adapter, your pairs, recent log) to paste into a GitHub issue. It includes your AirPods' names.
- Settings, images and the log are in `%AppData%\PodBridge`. Uninstalling leaves them there; delete the folder to remove them too.

## Known limits

- Noise-control modes, stem controls and exact-pair identification need Apple's private protocol, which on Windows means a kernel driver. They're not included.
- Two pairs of the *same model* can't be told apart, including someone else's nearby. Calibration helps by requiring the case to be close.

## For developers

Push to `main` with a higher `<Version>` in `PodBridge.csproj` and GitHub Actions (`.github/workflows/release.yml`) builds, packages (with [Velopack](https://velopack.io)) and publishes the release; installed copies update themselves. Pushes that don't change `<Version>` don't publish anything. `build.cmd` makes a local test copy in `dist\` that never updates itself.
