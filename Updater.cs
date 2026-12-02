using System.Reflection;
using Velopack;
using Velopack.Sources;

namespace PodBridge;

/// <summary>
/// Keeps an installed PodBridge up to date from the GitHub releases it was built from.
/// Checks shortly after start and then every few hours, downloads new versions in the background,
/// and installs them (a quick restart) as soon as no AirPods are connected.
/// Does nothing for a local developer build, which isn't installed and has no update address.
/// </summary>
internal sealed class Updater
{
    static readonly TimeSpan FirstCheckDelay = TimeSpan.FromSeconds(30);
    static readonly TimeSpan CheckInterval = TimeSpan.FromHours(4);

    readonly UpdateManager? _mgr;
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 60_000 };
    DateTime _nextCheck = DateTime.Now + FirstCheckDelay;
    bool _busy;

    /// <summary>The release that's downloaded and waiting to be installed, if any.</summary>
    public VelopackAsset? Ready { get; private set; }

    /// <summary>With automatic updates off: a newer version found on GitHub but not downloaded yet.</summary>
    public string? Available => _available?.TargetFullRelease.Version.ToString();
    UpdateInfo? _available;

    /// <summary>Raised (with the version) when automatic updates are off and a newer version turns up.</summary>
    public event Action<string>? FoundUpdate;

    /// <summary>Asked before installing automatically; return false to wait (e.g. AirPods in use).</summary>
    public Func<bool> CanRestartNow { get; set; } = () => true;

    /// <summary>When this returns false, nothing happens on its own; Check Now and Restart to Update still work.</summary>
    public Func<bool> Automatic { get; set; } = () => true;

    /// <summary>Called to shut PodBridge down cleanly so the update can be installed.</summary>
    public Action? ExitApp { get; set; }

    /// <summary>Where updates come from, baked in at build time by the release workflow.</summary>
    public static string? FeedUrl =>
        typeof(Updater).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "UpdateUrl")?.Value is { Length: > 0 } url ? url : null;

    public bool Enabled => _mgr != null;

    /// <summary>True when running from the Setup install (…\PodBridge\current\PodBridge.exe next to ..\Update.exe).</summary>
    public static bool IsInstalledCopy
    {
        get
        {
            var dir = Path.GetDirectoryName(Environment.ProcessPath);
            return dir != null && Path.GetFileName(dir).Equals("current", StringComparison.OrdinalIgnoreCase)
                && File.Exists(Path.Combine(Path.GetDirectoryName(dir)!, "Update.exe"));
        }
    }

    public Updater()
    {
        if (FeedUrl is not string url) { Log.Event("Updates: off (developer build)."); return; }
        try
        {
            var mgr = new UpdateManager(new GithubSource(url, null, prerelease: false));
            if (!mgr.IsInstalled) { Log.Event("Updates: off (not installed with Setup)."); return; }
            _mgr = mgr;
            Ready = mgr.UpdatePendingRestart;
        }
        catch (Exception ex)
        {
            Log.Event("Updates: couldn't start: " + ex.Message);
            return;
        }
        _timer.Tick += async (_, _) => await TickAsync();
        _timer.Start();
    }

    async Task TickAsync()
    {
        if (_busy || _mgr == null) return;
        _busy = true;
        try
        {
            bool auto = Automatic();
            if (Ready == null && DateTime.Now >= _nextCheck)
            {
                _nextCheck = DateTime.Now + CheckInterval;
                if (auto) await CheckAsync(userAsked: false);
                else await LookAsync();
            }
            if (auto && Ready != null && CanRestartNow()) InstallNow();
        }
        finally { _busy = false; }
    }

    /// <summary>Automatic updates off: only asks GitHub whether there's a newer version, and says so once.</summary>
    async Task LookAsync()
    {
        try
        {
            var info = await _mgr!.CheckForUpdatesAsync();
            if (info == null) return;
            bool isNew = Available != info.TargetFullRelease.Version.ToString();
            _available = info;
            if (isNew)
            {
                Log.Event($"Updates: version {Available} is available (automatic updates are off).");
                FoundUpdate?.Invoke(Available!);
            }
        }
        catch (Exception ex)
        {
            Log.Event("Updates: check failed: " + ex.Message);
        }
    }

    /// <summary>Downloads the newest version if needed, then installs it and restarts PodBridge.</summary>
    public async Task<string> UpdateNowAsync()
    {
        string result = Ready != null ? "" : await CheckAsync();
        if (Ready == null) return result;
        InstallNow();
        return "";
    }

    /// <summary>Checks GitHub for a newer version and downloads it. Returns a short status line.</summary>
    public async Task<string> CheckAsync(bool userAsked = true)
    {
        if (_mgr == null) return "Updates are off for this copy of PodBridge.";
        if (Ready != null) return $"Version {Ready.Version} is ready to install.";
        try
        {
            var info = await _mgr.CheckForUpdatesAsync();
            if (info == null)
            {
                if (userAsked) Log.Event("Updates: PodBridge is up to date.");
                return "PodBridge is up to date.";
            }
            var target = info.TargetFullRelease;
            Log.Event($"Updates: downloading version {target.Version}…");
            await _mgr.DownloadUpdatesAsync(info);
            Ready = target;
            _available = null;
            Log.Event($"Updates: version {target.Version} downloaded; it installs when no AirPods are connected.");
            return $"Version {target.Version} downloaded.";
        }
        catch (Exception ex)
        {
            Log.Event("Updates: check failed: " + ex.Message);
            return "Couldn't check for updates: " + ex.Message;
        }
    }

    /// <summary>Hands the downloaded version to the Velopack updater, then quits; it restarts PodBridge.</summary>
    public void InstallNow()
    {
        if (_mgr == null || Ready == null) return;
        try
        {
            Log.Event($"Updates: installing version {Ready.Version} and restarting.");
            _timer.Stop();
            _mgr.WaitExitThenApplyUpdates(Ready, silent: true, restart: true);
            ExitApp?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Event("Updates: couldn't install: " + ex.Message);
            _timer.Start();
        }
    }
}
