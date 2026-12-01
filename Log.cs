namespace PodBridge;

internal sealed record LogEntry(DateTime Time, string Kind, string Text, bool Mine);

/// <summary>In-memory ring buffer for the scan log window, mirrored to %AppData%\PodBridge\podbridge.log.</summary>
internal static class Log
{
    const int MaxEntries = 3000;
    const long MaxFileBytes = 5_000_000;
    static readonly object Lock = new();
    static readonly Queue<LogEntry> Buffer = new();

    public static bool WriteAdvertisementsToFile { get; set; } = true;
    public static string FilePath => Path.Combine(AppSettings.Dir, "podbridge.log");
    public static event Action<LogEntry>? Added;

    public static void Event(string text) => Add(new LogEntry(DateTime.Now, "EVT", text, true));
    public static void Adv(string text, bool mine) => Add(new LogEntry(DateTime.Now, "ADV", text, mine));

    public static LogEntry[] Snapshot()
    {
        lock (Lock) return Buffer.ToArray();
    }

    public static string Format(LogEntry e) => $"{e.Time:HH:mm:ss.fff}  {e.Kind}  {e.Text}";

    static void Add(LogEntry e)
    {
        lock (Lock)
        {
            Buffer.Enqueue(e);
            while (Buffer.Count > MaxEntries) Buffer.Dequeue();
            if (e.Kind == "EVT" || WriteAdvertisementsToFile) WriteFile(e);
        }
        try { Added?.Invoke(e); } catch { }
    }

    static void WriteFile(LogEntry e)
    {
        try
        {
            Directory.CreateDirectory(AppSettings.Dir);
            var fi = new FileInfo(FilePath);
            if (fi.Exists && fi.Length > MaxFileBytes) File.Move(FilePath, FilePath + ".old", true);
            File.AppendAllText(FilePath, $"{e.Time:yyyy-MM-dd} {Format(e)}{Environment.NewLine}");
        }
        catch { }
    }
}
