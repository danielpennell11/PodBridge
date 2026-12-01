# PodBridge

Windows tray app (.NET 8 WinForms, C#) that makes AirPods behave more like they do on a Mac. Single project, all sources at the repo root.

## Build
- `dotnet build -c Release` to check it compiles.
- `build.cmd` publishes a local test copy to `dist\` (no update address, never self-updates).

## Releases and auto-update
- Installer and self-update use Velopack (`Updater.cs`, `VelopackApp.Build().Run()` at the top of `Program.Main`).
- `.github/workflows/release.yml` runs on every push to `main`. It publishes a GitHub release `v<Version>` only when `<Version>` in `PodBridge.csproj` has no release yet.
- **To ship a change: bump `<Version>` in `PodBridge.csproj`, commit, push to `main`.** Keep README.md accurate for new users (it is the public install guide).
- The workflow passes `-p:UpdateUrl=<repo url>`; the csproj embeds it as `AssemblyMetadata("UpdateUrl")`. Builds without it have updates turned off.
- Keep `VPK_VERSION` in the workflow equal to the Velopack package version in the csproj.
- User data lives in `%AppData%\PodBridge` (settings, images, log), separate from the install folder `%LocalAppData%\PodBridge`.
