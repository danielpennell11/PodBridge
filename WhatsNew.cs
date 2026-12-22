namespace PodBridge;

/// <summary>
/// Short notes shown once after an update (a notification that opens Settings › About, where they're listed).
/// Add an entry for each release whose changes people should notice.
/// </summary>
internal static class WhatsNew
{
    static readonly Dictionary<string, string[]> Notes = new()
    {
        ["0.12.6"] = new[]
        {
            "The frosted glass behind the popup and tray panel is now live: it follows whatever is behind it.",
        },
        ["0.12.5"] = new[]
        {
            "Connect cards only pop up while you're at the PC, not all night while you sleep with your AirPods in.",
        },
        ["0.12.4"] = new[]
        {
            "Fixed: Spotify on this PC still pulled your AirPods over when it was only controlling music on your phone.",
        },
        ["0.12.3"] = new[]
        {
            "Spotify on this PC no longer pulls your AirPods over when it's only controlling music on your phone.",
        },
        ["0.12.2"] = new[]
        {
            "Choose how the tray icon shows battery: Ring, Bar, Number or Low (Settings › General).",
            "The tray menu opens at the cursor the first time, too.",
        },
        // 0.12.1 repeats 0.12.0's notes so anyone updating straight from 0.11 still sees them.
        ["0.12.1"] = new[]
        {
            "A battery ring on the tray icon, and a battery history graph in Settings › Devices.",
            "A card with Bring Back when your iPhone takes your AirPods.",
            "Switch between pairs from the tray menu or flyout.",
            "You can turn off automatic updates in Settings › About; Check Now shows when it's checking.",
        },
        ["0.12.0"] = new[]
        {
            "A battery ring on the tray icon, and a battery history graph in Settings › Devices.",
            "A card with Bring Back when your iPhone takes your AirPods.",
            "Switch between pairs from the tray menu or flyout.",
            "You can turn off automatic updates in Settings › About.",
        },
        ["0.11.4"] = new[]
        {
            "A new app icon.",
        },
        ["0.11.1"] = new[]
        {
            "New: pause only when both AirPods are out (Settings › Automatic › Pause when).",
        },
        ["0.11.0"] = new[]
        {
            "A much smaller download: PodBridge now uses Microsoft's .NET 10 runtime.",
            "Sound moves to your AirPods when they connect, and back afterwards.",
            "Settings › Advanced › Copy diagnostics makes a report to send with a bug.",
        },
        ["0.10.0"] = new[]
        {
            "Sound moves to your AirPods when they connect, and back afterwards.",
            "Settings › Advanced › Copy diagnostics makes a report to send with a bug.",
            "Notes like these after each update.",
        },
    };

    public static string Version => typeof(WhatsNew).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    /// <summary>Notes for the running version, if there are any.</summary>
    public static string[]? Current => Notes.GetValueOrDefault(Version);

    /// <summary>
    /// True once per version, after an update. A fresh install (no pairs yet) doesn't count; settings from
    /// before this feature existed have no version recorded, which counts as an update.
    /// </summary>
    public static bool ShouldShow(AppSettings s)
    {
        bool updated = s.LastVersion != Version && (s.LastVersion != null || s.Devices.Count > 0);
        s.LastVersion = Version;
        return updated && Current != null;
    }
}
