using System.Diagnostics;
using System.Runtime.InteropServices;
using static PodBridge.BluetoothAudio;

namespace PodBridge;

/// <summary>
/// Is an app actually making sound on this PC? Windows' media controls only say an app is
/// "Playing", and some apps say that while the sound is somewhere else: Spotify does when it's a
/// remote for Spotify Connect on your phone. This looks at the app's own audio streams instead
/// (the per-app meters in the Volume mixer).
/// </summary>
internal static class AppAudio
{
    public enum Result { Audible, Silent, Unknown }

    /// <summary>
    /// Process name to look for, from a media-controls app ID: "Spotify.exe" → "spotify",
    /// "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify" → "spotify", "Chrome" → "chrome".
    /// </summary>
    public static string KeyFor(string appId)
    {
        string s = appId;
        int bang = s.LastIndexOf('!');
        if (bang >= 0) s = s[(bang + 1)..];
        int slash = Math.Max(s.LastIndexOf('\\'), s.LastIndexOf('/'));
        if (slash >= 0) s = s[(slash + 1)..];
        if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s[..^4];
        return s.Trim().ToLowerInvariant();
    }

    /// <summary>
    /// Watches the app's audio for up to <paramref name="within"/>. Audible as soon as any of its
    /// streams has sound; Silent if it's running but stays quiet; Unknown when no running process
    /// matches the app ID (then we can't tell, and callers should behave as before).
    /// </summary>
    public static async Task<Result> ListenAsync(string appId, TimeSpan within) => (await ListenWhyAsync(appId, within)).Result;

    /// <summary>Same as <see cref="ListenAsync"/>, plus a few words on how it decided, for the log.</summary>
    public static async Task<(Result Result, string Why)> ListenWhyAsync(string appId, TimeSpan within)
    {
        string key = KeyFor(appId);
        HashSet<int> pids;
        try { pids = Process.GetProcessesByName(key).Select(p => { using (p) return p.Id; }).ToHashSet(); }
        catch (Exception ex) { return (Result.Unknown, "couldn't list processes: " + ex.Message); }
        if (key.Length == 0 || pids.Count == 0) return (Result.Unknown, $"no running process named \"{key}\"");

        var until = DateTime.UtcNow + within;
        while (true)
        {
            float? peak = PeakOf(pids);
            if (peak == null) return (Result.Unknown, "couldn't read the sound meters: " + LastError);
            if (peak > 0.0005f) return (Result.Audible, $"sound from {key} (peak {peak:0.000})");
            if (DateTime.UtcNow >= until) return (Result.Silent, $"no sound from {key} for {within.TotalSeconds:0.#} s");
            await Task.Delay(100);
        }
    }

    /// <summary>Loudest current peak across the given processes' output streams, or null if the meters can't be read.</summary>
    static float? PeakOf(HashSet<int> pids)
    {
        var all = Streams(pids);
        return all == null ? null : all.Count == 0 ? 0 : all.Max(x => x.Peak);
    }

    /// <summary>One output stream: which sound device (its ID), which process, state (0 inactive, 1 active, 2 expired) and current peak.</summary>
    public record Stream(string Device, int Pid, int State, float Peak);

    /// <summary>All output streams of the given processes (every process if null), or null if the meters can't be read.</summary>
    public static List<Stream>? Streams(HashSet<int>? pids)
    {
        try
        {
            var list = new List<Stream>();
            var en = BluetoothAudio.CreateEnumerator();
            if (en.EnumAudioEndpoints(0 /* render */, 0x1 /* active */, out var devices) != 0) return null;
            devices.GetCount(out uint n);
            var iid = typeof(IAudioSessionManager2).GUID;
            for (uint i = 0; i < n; i++)
            {
                if (devices.Item(i, out var dev) != 0) continue;
                dev.GetId(out string id);
                if (dev.Activate(ref iid, 0x17, IntPtr.Zero, out object o) != 0) continue;
                var mgr = (IAudioSessionManager2)o;
                if (mgr.GetSessionEnumerator(out var sessions) != 0) continue;
                sessions.GetCount(out int count);
                for (int j = 0; j < count; j++)
                {
                    if (sessions.GetSession(j, out object s) != 0) continue;
                    if (s is not IAudioSessionControl2 c || c.GetProcessId(out uint pid) < 0) continue;
                    if (pids != null && !pids.Contains((int)pid)) continue;
                    c.GetState(out int state);
                    float peak = 0;
                    if (s is IAudioMeterInformation meter && meter.GetPeakValue(out float p) == 0) peak = p;
                    list.Add(new Stream(id ?? "", (int)pid, state, peak));
                }
            }
            return list;
        }
        catch (Exception ex)
        {
            LastError = ex.GetType().Name + ": " + ex.Message;
            return null;
        }
    }

    static string LastError = "";

    /// <summary>PIDs of the running processes for a media app ID (empty if none).</summary>
    public static HashSet<int> PidsFor(string appId)
    {
        try { return Process.GetProcessesByName(KeyFor(appId)).Select(p => { using (p) return p.Id; }).ToHashSet(); }
        catch { return new(); }
    }

    // ---- COM interop ----------------------------------------------------------------------

    // The sound-device enumerator and IMMDevice come from BluetoothAudio: declaring the same COM
    // class twice makes the second one fail (see BluetoothAudio.CreateEnumerator).

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr sessionGuid, uint flags, out IntPtr control);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr sessionGuid, uint flags, out IntPtr volume);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2
    {
        // IAudioSessionControl
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName(out IntPtr name);
        [PreserveSig] int SetDisplayName(IntPtr name, IntPtr context);
        [PreserveSig] int GetIconPath(out IntPtr path);
        [PreserveSig] int SetIconPath(IntPtr path, IntPtr context);
        [PreserveSig] int GetGroupingParam(out Guid param);
        [PreserveSig] int SetGroupingParam(IntPtr param, IntPtr context);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr client);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr client);
        // IAudioSessionControl2
        [PreserveSig] int GetSessionIdentifier(out IntPtr id);
        [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr id);
        [PreserveSig] int GetProcessId(out uint pid);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioMeterInformation
    {
        [PreserveSig] int GetPeakValue(out float peak);
    }
}
