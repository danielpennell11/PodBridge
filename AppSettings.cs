using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace PodBridge;

/// <summary>One pair of AirPods. Added automatically the first time a pair is connected.</summary>
internal sealed class DeviceProfile
{
    /// <summary>Name shown in PodBridge. Also the name of its images folder.</summary>
    public string DisplayName { get; set; } = "AirPods";

    /// <summary>Model ID from the Bluetooth broadcast (see the scan log).</summary>
    public string? ModelHex { get; set; }

    /// <summary>The pair's Bluetooth name in Windows, e.g. "Sam's AirPods Pro".</summary>
    public string? EndpointName { get; set; }

    /// <summary>Optional: use a different images folder than %AppData%\PodBridge\images\&lt;DisplayName&gt;.</summary>
    public string? ImageFolder { get; set; }
}

internal sealed class AppSettings
{
    public List<DeviceProfile> Devices { get; set; } = new();

    /// <summary>Only Windows sound devices with this text in their name are considered.</summary>
    public string EndpointNameMatch { get; set; } = "AirPods";

    /// <summary>Signal strength (dBm, closer to 0 = closer) needed before offering to connect. Set by calibration.</summary>
    public int PopupMinRssi { get; set; } = -65;
    public int? CalibratedDeskRssi { get; set; }

    /// <summary>Weakest signal still tracked for battery/ear detection.</summary>
    public int TrackMinRssi { get; set; } = -85;

    /// <summary>Minimum signal to learn a new pair while it's connected.</summary>
    public int LearnMinRssi { get; set; } = -70;

    public bool NearbyPopup { get; set; } = true;
    public int SnoozeMinutes { get; set; } = 10;
    public bool EarDetection { get; set; } = true;
    /// <summary>Pause only once both AirPods are out (and resume when one goes back in), instead of either one.</summary>
    public bool PauseOnlyWhenBothOut { get; set; } = false;
    public bool AutoDisconnectInCase { get; set; } = true;
    public int AutoDisconnectSeconds { get; set; } = 10;
    public bool BatteryPopupOnCaseOpen { get; set; } = true;
    /// <summary>Older on/off form of <see cref="WhenPlaying"/>; still read so existing settings carry over.</summary>
    public bool AutoConnectWhenPlaying { get; set; } = false;

    /// <summary>When a player starts on this PC: "Off", "Ask" (show the Connect card) or "Connect" (switch automatically).</summary>
    public string? WhenPlaying { get; set; }

    [JsonIgnore]
    public string WhenPlayingMode => WhenPlaying is "Off" or "Ask" or "Connect" ? WhenPlaying : AutoConnectWhenPlaying ? "Connect" : "Off";
    public bool LowBatteryAlerts { get; set; } = true;
    public int LowBatteryPercent { get; set; } = 20;
    public bool Hotkey { get; set; } = true;
    public string HotkeyLetter { get; set; } = "A";
    public int AnimationFps { get; set; } = 30;
    public bool FrostedGlass { get; set; } = true;
    /// <summary>Make the AirPods Windows' sound output when they connect, and go back to the previous device after.</summary>
    public bool SwitchOutput { get; set; } = true;
    /// <summary>Check for, download and install new versions on its own. When off, updates only happen from Settings › About.</summary>
    public bool AutoUpdate { get; set; } = true;
    /// <summary>Show a card with Bring Back when another device (your iPhone) takes the AirPods from this PC.</summary>
    public bool MovedAwayCard { get; set; } = true;
    /// <summary>While connected, draw the battery level on the tray icon.</summary>
    public bool TrayBattery { get; set; } = true;
    /// <summary>How: one of <see cref="PodBridge.TrayBattery.Styles"/> (Ring unless you pick another).</summary>
    public string? TrayBatteryStyle { get; set; }
    public string TrayBatteryLook => PodBridge.TrayBattery.Styles.Contains(TrayBatteryStyle) ? TrayBatteryStyle! : PodBridge.TrayBattery.DefaultStyle;
    /// <summary>The newest version we've told you about while automatic updates are off (so it's said once).</summary>
    public string? NotifiedUpdate { get; set; }
    /// <summary>The version that last ran, so "What's new" shows once after an update.</summary>
    public string? LastVersion { get; set; }
    /// <summary>"System" (follow Windows), "Light" or "Dark".</summary>
    public string? Appearance { get; set; } = "System";
    public bool LogAdvertisementsToFile { get; set; } = false;

    /// <summary>Only turn on if your Bluetooth adapter misses broadcasts in the default passive mode.</summary>
    public bool ActiveScanning { get; set; } = false;

    /// <summary>
    /// How often to listen for AirPods while a pair is connected and you may be listening:
    /// "Continuous" (fastest ear detection, can cause skips on some adapters),
    /// "Balanced" (2.5 s every 8 s), "Minimal" (2.5 s every 30 s).
    /// </summary>
    public string ScanWhileListening { get; set; } = "Balanced";

    // v0.1 settings, migrated into Devices on load.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? DisplayName { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? PinnedModelHex { get; set; }

    public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PodBridge");
    public static string FilePath => Path.Combine(Dir, "settings.json");

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        AppSettings s;
        try
        {
            s = File.Exists(FilePath)
                ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings()
                : new AppSettings();
        }
        catch (Exception ex)
        {
            Log.Event("Couldn't read settings.json, using defaults: " + ex.Message);
            s = new AppSettings();
        }
        s.Devices ??= new List<DeviceProfile>();
        s.Migrate();
        s.Save();
        return s;
    }

    void Migrate()
    {
        if (PinnedModelHex != null && !Devices.Any(d => string.Equals(d.ModelHex, PinnedModelHex, StringComparison.OrdinalIgnoreCase)))
        {
            // v0.1 only ever learned the Pro 3s.
            string name = ProximityMessage.KnownName(PinnedModelHex) ?? "AirPods Pro 3";
            Devices.Add(new DeviceProfile { DisplayName = name, ModelHex = PinnedModelHex });
            Log.Event($"Moved your v0.1 AirPods (model {PinnedModelHex}) into the device list as \"{name}\".");
        }
        PinnedModelHex = null;
        DisplayName = null;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception ex)
        {
            Log.Event("Couldn't save settings: " + ex.Message);
        }
    }
}

internal static class Startup
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name = "PodBridge";

    public static bool IsEnabled
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue(Name) != null;
        }
    }

    static string Command => $"\"{Environment.ProcessPath}\"";

    /// <summary>If start-with-Windows is on but points at an old copy (e.g. before installing), point it here.</summary>
    public static void Repair()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (k?.GetValue(Name) is string cmd && !string.Equals(cmd, Command, StringComparison.OrdinalIgnoreCase))
            {
                k.SetValue(Name, Command);
                Log.Event($"Start with Windows now points to {Environment.ProcessPath} (was {cmd}).");
            }
        }
        catch (Exception ex)
        {
            Log.Event("Couldn't check start-with-Windows: " + ex.Message);
        }
    }

    public static void Set(bool on)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (on) k.SetValue(Name, Command);
            else k.DeleteValue(Name, false);
        }
        catch (Exception ex)
        {
            Log.Event("Couldn't change start-with-Windows: " + ex.Message);
        }
    }
}
