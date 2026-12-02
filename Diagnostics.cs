using System.Text;
using System.Text.Json;
using Microsoft.Win32;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace PodBridge;

/// <summary>
/// A plain-text report for troubleshooting (Settings › Advanced › Copy diagnostics): versions, the
/// Bluetooth adapter, each pair's state, the sound devices PodBridge sees, settings and recent log.
/// It includes the pairs' Bluetooth names, so the user decides where to send it.
/// </summary>
internal static class Diagnostics
{
    const int LogLines = 300;

    public static async Task<string> BuildAsync(AppSettings s, IReadOnlyList<DeviceState> devices,
                                                IReadOnlyList<BluetoothAudio.EndpointInfo> endpoints, Updater updater)
    {
        var sb = new StringBuilder();
        string version = typeof(Diagnostics).Assembly.GetName().Version?.ToString(3) ?? "?";
        sb.AppendLine($"PodBridge {version} diagnostics, {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"Install: {(Updater.IsInstalledCopy ? "Setup" : "developer/portable copy")}, updates {(updater.Enabled ? (s.AutoUpdate ? "on" : "manual") : "off")}"
                      + (updater.Ready != null ? $", {updater.Ready.Version} downloaded" : ""));
        sb.AppendLine($"Windows: {WindowsVersion()}, {(Environment.Is64BitOperatingSystem ? "64" : "32")}-bit, {System.Runtime.InteropServices.RuntimeInformation.OSArchitecture}");
        sb.AppendLine($".NET: {Environment.Version}");
        sb.AppendLine("Bluetooth: " + await AdapterAsync());
        sb.AppendLine();

        sb.AppendLine("Pairs:");
        if (devices.Count == 0) sb.AppendLine("  (none set up)");
        foreach (var d in devices)
        {
            var p = d.Profile;
            string seen = d.LastTime == DateTime.MinValue ? "not heard yet" : $"last heard {(DateTime.Now - d.LastTime).TotalSeconds:0}s ago";
            sb.AppendLine($"  {d.Name}: model {p.ModelHex ?? "?"} ({ProximityMessage.KnownName(p.ModelHex) ?? "unknown"}), " +
                          $"Windows name \"{p.EndpointName ?? "-"}\", {(d.Connected ? "connected" : d.EndpointFound ? "paired, not connected" : "not paired")}, {seen}");
            if (d.Last is { } m)
                sb.AppendLine($"    {m.BatteryText()}  in ear {m.InEarCount}  in case {(m.InCase ? 1 : 0)}  status {m.Status:X2}  raw {Convert.ToHexString(m.Raw)}");
        }
        sb.AppendLine();

        sb.AppendLine("Sound devices:");
        if (endpoints.Count == 0) sb.AppendLine("  (none found)");
        foreach (var e in endpoints)
            sb.AppendLine($"  {(e.Flow == BluetoothAudio.ERender ? "out" : "in ")}  {e.Name}  [{StateName(e.State)}]  model {e.AppleModel ?? "-"}");
        sb.AppendLine();

        sb.AppendLine("Settings:");
        sb.AppendLine(JsonSerializer.Serialize(s, new JsonSerializerOptions { WriteIndented = true }));
        sb.AppendLine();

        var log = Log.Snapshot();
        sb.AppendLine($"Log (last {Math.Min(LogLines, log.Length)} of {log.Length}):");
        foreach (var e in log.Skip(Math.Max(0, log.Length - LogLines)))
            sb.AppendLine(Log.Format(e));
        return sb.ToString();
    }

    static string StateName(uint st) => st switch
    {
        BluetoothAudio.StateActive => "active",
        BluetoothAudio.StateDisabled => "disabled",
        BluetoothAudio.StateNotPresent => "not present",
        BluetoothAudio.StateUnplugged => "unplugged",
        _ => st.ToString(),
    };

    static string WindowsVersion()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            string name = k?.GetValue("ProductName") as string ?? "Windows";
            if (Environment.OSVersion.Version.Build >= 22000) name = name.Replace("Windows 10", "Windows 11");
            return $"{name} {k?.GetValue("DisplayVersion")} (build {k?.GetValue("CurrentBuild")}.{k?.GetValue("UBR")})";
        }
        catch { return Environment.OSVersion.VersionString; }
    }

    static async Task<string> AdapterAsync()
    {
        try
        {
            var a = await BluetoothAdapter.GetDefaultAsync();
            if (a == null) return "no adapter found";
            var info = await DeviceInformation.CreateFromIdAsync(a.DeviceId);
            return $"{info.Name}, LE {(a.IsLowEnergySupported ? "yes" : "no")}, central role {(a.IsCentralRoleSupported ? "yes" : "no")}, " +
                   $"extended advertising {(a.IsExtendedAdvertisingSupported ? "yes" : "no")}";
        }
        catch (Exception ex) { return "couldn't read: " + ex.Message; }
    }
}
