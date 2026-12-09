using System.Diagnostics;
using System.Runtime.InteropServices;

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
    public static async Task<Result> ListenAsync(string appId, TimeSpan within)
    {
        string key = KeyFor(appId);
        HashSet<int> pids;
        try { pids = Process.GetProcessesByName(key).Select(p => { using (p) return p.Id; }).ToHashSet(); }
        catch { return Result.Unknown; }
        if (key.Length == 0 || pids.Count == 0) return Result.Unknown;

        var until = DateTime.UtcNow + within;
        while (true)
        {
            float? peak = PeakOf(pids);
            if (peak == null) return Result.Unknown;
            if (peak > 0.0005f) return Result.Audible;
            if (DateTime.UtcNow >= until) return Result.Silent;
            await Task.Delay(100);
        }
    }

    /// <summary>Loudest current peak across the given processes' output streams, or null if the meters can't be read.</summary>
    static float? PeakOf(HashSet<int> pids)
    {
        try
        {
            var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            if (en.EnumAudioEndpoints(0 /* render */, 0x1 /* active */, out var devices) != 0) return null;
            devices.GetCount(out uint n);
            float loudest = 0;
            var iid = typeof(IAudioSessionManager2).GUID;
            for (uint i = 0; i < n; i++)
            {
                if (devices.Item(i, out var dev) != 0) continue;
                if (dev.Activate(ref iid, 0x17, IntPtr.Zero, out object o) != 0) continue;
                var mgr = (IAudioSessionManager2)o;
                if (mgr.GetSessionEnumerator(out var sessions) != 0) continue;
                sessions.GetCount(out int count);
                for (int j = 0; j < count; j++)
                {
                    if (sessions.GetSession(j, out object s) != 0) continue;
                    if (s is not IAudioSessionControl2 c || c.GetProcessId(out uint pid) < 0) continue;
                    if (!pids.Contains((int)pid)) continue;
                    if (s is IAudioMeterInformation meter && meter.GetPeakValue(out float peak) == 0)
                        loudest = Math.Max(loudest, peak);
                }
            }
            return loudest;
        }
        catch
        {
            return null;
        }
    }

    // ---- COM interop ----------------------------------------------------------------------

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumeratorComObject { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint stateMask, out IMMDeviceCollection devices);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, uint clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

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
