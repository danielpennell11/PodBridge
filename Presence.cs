using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PodBridge;

/// <summary>
/// Are you at this PC right now? Used so cards that ask you something (Connect, Bring Back)
/// don't pop up all night while you fall asleep with your AirPods in.
/// "At the PC" means the PC is unlocked and the keyboard or mouse was used recently.
/// </summary>
internal static class Presence
{
    public static readonly TimeSpan Recent = TimeSpan.FromMinutes(2);

    static bool _locked;
    static bool _started;

    /// <summary>Starts watching for lock/unlock. Call once from the UI thread.</summary>
    public static void Start()
    {
        if (_started) return;
        _started = true;
        SystemEvents.SessionSwitch += (_, e) =>
        {
            if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect)
                _locked = true;
            else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect or SessionSwitchReason.SessionLogon)
                _locked = false;
        };
    }

    public static bool Locked => _locked;

    /// <summary>Time since the last keyboard or mouse input, or null if Windows won't say.</summary>
    public static TimeSpan? Idle
    {
        get
        {
            var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
            if (!GetLastInputInfo(ref info)) return null;
            uint ms = unchecked((uint)Environment.TickCount - info.dwTime);
            return TimeSpan.FromMilliseconds(ms);
        }
    }

    public static bool AtPc => IsAtPc(Idle, Locked, Recent);

    /// <summary>Unlocked and used within <paramref name="recent"/>; if idle time is unknown, assume you're there.</summary>
    public static bool IsAtPc(TimeSpan? idle, bool locked, TimeSpan recent) =>
        !locked && (idle == null || idle <= recent);

    /// <summary>Short reason for the log, e.g. "PC locked" or "no keyboard or mouse use for 14 min".</summary>
    public static string AwayReason()
    {
        if (Locked) return "PC locked";
        var idle = Idle ?? TimeSpan.Zero;
        return idle.TotalMinutes >= 1
            ? $"no keyboard or mouse use for {(int)idle.TotalMinutes} min"
            : $"no keyboard or mouse use for {(int)idle.TotalSeconds} s";
    }

    [StructLayout(LayoutKind.Sequential)]
    struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

    [DllImport("user32.dll")]
    static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
}
