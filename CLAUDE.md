# PodBridge

Windows tray app (.NET 10 WinForms, C#; needs the .NET 10 SDK to build) that makes AirPods behave more like they do on a Mac. Single project, all sources at the repo root.

## Tests
- `dotnet test tests/PodBridge.Tests` (xunit; decoding, model/image lookup, settings migration, What's new). CI (`ci.yml`) runs them on PRs and branches; `release.yml` runs them before publishing.
- Add a test with any change to broadcast decoding or model IDs; real captures from the scan log make good test data.

## Build
- `dotnet build -c Release` to check it compiles.
- `build.cmd` publishes a local test copy to `dist\` (no update address, never self-updates).

## Look and feel
- Settings follow the same design language as the sibling app Switchboard (F:\Apps\Switchboard): sidebar header with the app icon, coloured rounded-square page icons (`Glyphs.cs`, same SVG paths and colours), About page with Updates / Settings and log / Quit rows.
- The app icon (`PodBridge.ico`, `Assets/app.png`, embedded as `PodBridge.app.png`) is the user-chosen "AirPods symbol" design: flat white AirPods Pro shapes with the details cut out, on a blue continuous-corner tile. To rebuild it: render with `--models 2420 --shots icon --style glyph` (Blender, OCIO unset) into `<dir>/c_glyph`, then `python tools/IconConcepts/compose.py <dir> - --final F:\Apps\PodBridge`. `compose.py <dir> <out>` (with c_photo/c_glass/c_glyph renders) makes the six-concept comparison sheet the user picked from.

## Built-in AirPods images
- `Assets/Devices/<model>/{buds,case,case-closed,tray}.png` are embedded and used for any pair of that model unless the user chose their own image (`ImageStore.AddBuiltIn`; Settings shows Reset to go back).
- They are original Blender renders made by `tools/Renders/airpods.py` (never ship Apple's product photos), in the minimal **line** style (white fills, fine dark outlines). Re-render with Blender 5 from the repo root, with the OCIO variable cleared so Blender uses its own colour config:
  `env -u OCIO "C:/Program Files/Blender Foundation/Blender 5.0/blender.exe" -b -P tools/Renders/airpods.py -- --out Assets/Devices --style line`
- `--style` also takes `flat`, `duotone` (blue, matches the app icon) or `photo` (realistic Cycles render); the user chose `line`.
- Model shapes are parameters in `MODELS` at the top of that script (earbuds, cases, and `kind="max"` for AirPods Max); add a model there to add its images.
- AirPods (1st/2nd gen) are the exception: their buds are 2D vector art from `tools/ClassicArt` (3D blobs couldn't get the J shape). Render the case with Blender first (`--models 0220`), which writes `case-nobuds.png` + `.json`, then
  `dotnet run --project tools/ClassicArt -- <dir>/0220 <dir>/0220/case-nobuds.png` writes buds.png, tray.png and case.png. Copy those four (not case-nobuds) into Assets/Devices/0220.
- Models that look identical share images through `ImageStore.LooksLike` (AirPods 2→1, 4 ANC→4, Pro and Pro 2 Lightning→Pro 2 USB-C, Max USB-C→Max). Run PNGs through a lossless optimise after rendering to keep the installer small.

## Releases and auto-update
- Installer and self-update use Velopack (`Updater.cs`, `VelopackApp.Build().Run()` at the top of `Program.Main`).
- `.github/workflows/release.yml` runs on every push to `main`. It publishes a GitHub release `v<Version>` only when `<Version>` in `PodBridge.csproj` has no release yet.
- **To ship a change: bump `<Version>` in `PodBridge.csproj`, add a `WhatsNew.cs` entry for user-visible changes, commit, push to `main`.** Keep README.md accurate for new users (it is the public install guide).
- The workflow passes `-p:UpdateUrl=<repo url>`; the csproj embeds it as `AssemblyMetadata("UpdateUrl")`. Builds without it have updates turned off.
- Keep `VPK_VERSION` in the workflow equal to the Velopack package version in the csproj.
- The app is framework-dependent (`SelfContained=false`); `vpk pack --framework net10.0-x64-desktop` makes Setup and updates install the .NET 10 Desktop Runtime when missing. Keep that in step with `TargetFramework`.
- User data lives in `%AppData%\PodBridge` (settings, images, log, battery history in `battery\<model>.csv`), separate from the install folder `%LocalAppData%\PodBridge`.
