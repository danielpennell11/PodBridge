using System.Globalization;

namespace PodBridge;

/// <summary>One battery reading from a pair's broadcast. Levels are in Apple's 10% steps; null = not reported.</summary>
internal sealed record BatterySample(DateTime Time, int? Left, int? Right, int? Case,
                                     bool LeftCharging, bool RightCharging, bool CaseCharging)
{
    public bool SameLevels(BatterySample o) =>
        Left == o.Left && Right == o.Right && Case == o.Case
        && LeftCharging == o.LeftCharging && RightCharging == o.RightCharging && CaseCharging == o.CaseCharging;

    public string ToLine() => string.Join(",",
        ((DateTimeOffset)Time.ToUniversalTime()).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
        Left?.ToString(CultureInfo.InvariantCulture) ?? "", Right?.ToString(CultureInfo.InvariantCulture) ?? "",
        Case?.ToString(CultureInfo.InvariantCulture) ?? "",
        (LeftCharging ? "L" : "") + (RightCharging ? "R" : "") + (CaseCharging ? "C" : ""));

    public static BatterySample? Parse(string line)
    {
        var f = line.Split(',');
        if (f.Length < 5 || !long.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long t)) return null;
        static int? Level(string s) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) && v is >= 0 and <= 100 ? v : null;
        return new BatterySample(DateTimeOffset.FromUnixTimeSeconds(t).LocalDateTime, Level(f[1]), Level(f[2]), Level(f[3]),
            f[4].Contains('L'), f[4].Contains('R'), f[4].Contains('C'));
    }
}

/// <summary>
/// Battery readings for one pair over the last two weeks, kept in %AppData%\PodBridge\battery\&lt;model&gt;.csv.
/// A reading is stored when a level changes, or every 10 minutes while the levels hold, so gaps in
/// the file mean the AirPods weren't nearby.
/// </summary>
internal sealed class BatteryHistory
{
    public static readonly TimeSpan Keep = TimeSpan.FromDays(14);
    public static readonly TimeSpan Heartbeat = TimeSpan.FromMinutes(10);
    /// <summary>Readings further apart than this aren't joined up: the AirPods were away in between.</summary>
    public static readonly TimeSpan MaxGap = TimeSpan.FromMinutes(25);

    static readonly Dictionary<string, BatteryHistory> Cache = new(StringComparer.OrdinalIgnoreCase);

    readonly string? _path;
    public List<BatterySample> Samples { get; } = new();

    public BatteryHistory(string? path = null) => _path = path;

    public static string Dir => Path.Combine(AppSettings.Dir, "battery");

    public static BatteryHistory? For(DeviceProfile p)
    {
        if (string.IsNullOrEmpty(p.ModelHex)) return null;
        if (Cache.TryGetValue(p.ModelHex, out var h)) return h;
        h = new BatteryHistory(Path.Combine(Dir, p.ModelHex + ".csv"));
        h.Load(DateTime.Now);
        Cache[p.ModelHex] = h;
        return h;
    }

    /// <summary>Records a reading if it's news. Returns true when it was stored.</summary>
    public bool Add(BatterySample s)
    {
        if (s.Left == null && s.Right == null && s.Case == null) return false;
        if (Samples.Count > 0)
        {
            var last = Samples[^1];
            if (s.Time <= last.Time) return false;
            if (last.SameLevels(s) && s.Time - last.Time < Heartbeat) return false;
        }
        Samples.Add(s);
        if (_path != null)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                File.AppendAllText(_path, s.ToLine() + Environment.NewLine);
            }
            catch (Exception ex) { Log.Event("Couldn't save battery history: " + ex.Message); }
        }
        return true;
    }

    void Load(DateTime now)
    {
        if (_path == null || !File.Exists(_path)) return;
        try
        {
            var lines = File.ReadAllLines(_path);
            foreach (var l in lines)
                if (BatterySample.Parse(l) is { } s && now - s.Time < Keep) Samples.Add(s);
            Samples.Sort((a, b) => a.Time.CompareTo(b.Time));
            if (Samples.Count < lines.Length) // drop old readings from the file
                File.WriteAllLines(_path, Samples.Select(s => s.ToLine()));
        }
        catch (Exception ex) { Log.Event("Couldn't read battery history: " + ex.Message); }
    }

    /// <summary>
    /// How fast one bud drains while out of the case, in % per hour: the drop over every stretch of
    /// back-to-back readings where it wasn't charging. Null until there are a couple of hours of data.
    /// </summary>
    public static double? DrainPerHour(IReadOnlyList<BatterySample> samples, bool left)
    {
        double drop = 0, hours = 0;
        for (int i = 1; i < samples.Count; i++)
        {
            var a = samples[i - 1];
            var b = samples[i];
            if (b.Time - a.Time > MaxGap) continue;
            int? va = left ? a.Left : a.Right, vb = left ? b.Left : b.Right;
            bool charging = left ? a.LeftCharging || b.LeftCharging : a.RightCharging || b.RightCharging;
            if (va is not int x || vb is not int y || charging || y > x) continue;
            drop += x - y;
            hours += (b.Time - a.Time).TotalHours;
        }
        return hours >= 2 && drop >= 20 ? drop / hours : null;
    }

    /// <summary>A one-line summary of listening time per charge, or null without enough data.</summary>
    public static string? Summary(IReadOnlyList<BatterySample> samples)
    {
        double? l = DrainPerHour(samples, left: true), r = DrainPerHour(samples, left: false);
        static string Hours(double rate) => $"{Math.Round(100 / rate, 1):0.#} h";
        if (l is double a && r is double b)
        {
            string text = $"Out of the case, the left AirPod lasts about {Hours(a)} per charge and the right about {Hours(b)}.";
            double ratio = Math.Max(a, b) / Math.Min(a, b);
            if (ratio >= 1.25)
                text += $" The {(a > b ? "left" : "right")} one drains {Math.Round((ratio - 1) * 100):0}% faster.";
            return text;
        }
        if ((l ?? r) is double one)
            return $"Out of the case, the {(l != null ? "left" : "right")} AirPod lasts about {Hours(one)} per charge.";
        return null;
    }
}
