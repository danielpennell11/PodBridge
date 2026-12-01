using Windows.Media.Control;

namespace PodBridge;

/// <summary>
/// Pauses/resumes whatever is playing through Windows' media controls (Spotify, browsers,
/// most media players), and remembers which players *we* paused so we only resume those.
/// </summary>
internal sealed class MediaControl
{
    GlobalSystemMediaTransportControlsSessionManager? _manager;
    readonly HashSet<string> _pausedByUs = new();

    public bool HasPaused => _pausedByUs.Count > 0;

    public void Forget() => _pausedByUs.Clear();

    async Task<GlobalSystemMediaTransportControlsSessionManager?> ManagerAsync()
    {
        try { return _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync(); }
        catch { return null; }
    }

    static bool IsPlaying(GlobalSystemMediaTransportControlsSession s) =>
        s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

    public async Task<bool> IsAnythingPlayingAsync()
    {
        var m = await ManagerAsync();
        return m != null && m.GetSessions().Any(IsPlaying);
    }

    /// <summary>App IDs (e.g. "Spotify.exe", "chrome") whose media is playing right now.</summary>
    public async Task<HashSet<string>> PlayingAppsAsync()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var m = await ManagerAsync();
        if (m == null) return set;
        foreach (var s in m.GetSessions())
            if (IsPlaying(s)) set.Add(s.SourceAppUserModelId);
        return set;
    }

    public async Task<bool> PauseAppAsync(string appId)
    {
        var m = await ManagerAsync();
        var s = m?.GetSessions().FirstOrDefault(x => string.Equals(x.SourceAppUserModelId, appId, StringComparison.OrdinalIgnoreCase));
        return s != null && IsPlaying(s) && await s.TryPauseAsync();
    }

    public async Task<bool> PlayAppAsync(string appId)
    {
        var m = await ManagerAsync();
        var s = m?.GetSessions().FirstOrDefault(x => string.Equals(x.SourceAppUserModelId, appId, StringComparison.OrdinalIgnoreCase));
        return s != null && !IsPlaying(s) && await s.TryPlayAsync();
    }

    public async Task<int> PauseAllPlayingAsync()
    {
        var m = await ManagerAsync();
        if (m == null) return 0;
        int n = 0;
        foreach (var s in m.GetSessions())
        {
            if (!IsPlaying(s)) continue;
            if (await s.TryPauseAsync())
            {
                _pausedByUs.Add(s.SourceAppUserModelId);
                n++;
            }
        }
        return n;
    }

    public async Task<int> ResumeOursAsync()
    {
        if (_pausedByUs.Count == 0) return 0;
        var m = await ManagerAsync();
        if (m == null) return 0;
        int n = 0;
        foreach (var s in m.GetSessions())
        {
            if (!_pausedByUs.Contains(s.SourceAppUserModelId) || IsPlaying(s)) continue;
            if (await s.TryPlayAsync()) n++;
        }
        _pausedByUs.Clear();
        return n;
    }
}
