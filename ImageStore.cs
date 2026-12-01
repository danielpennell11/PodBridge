using System.Drawing.Drawing2D;

namespace PodBridge;

/// <summary>
/// Optional per-pair images, chosen in Settings › Devices (stored in %AppData%\PodBridge\images\&lt;name&gt;\):
///   buds.png         earbuds: while connected
///   case.png         open case: when the case is opened nearby, and on the Connect card
///   case-closed.png  closed case: while not connected
///   tray.png/.ico    tray icon while this pair is connected
///   open\*.png      frame sequence played on the popup when you open the case (sorted by name)
/// Anything not chosen uses the built-in image for that AirPods model (Assets/Devices/&lt;model&gt;/, embedded),
/// and failing that a generic drawing.
/// </summary>
internal static class ImageStore
{
    internal sealed class Images
    {
        public Image? Buds, CaseOpen, CaseClosed, TrayPreview;
        public Icon? Tray;
        public List<Image> OpenFrames = new();
        /// <summary>Slots filled from the user's own files rather than the built-in images.</summary>
        public HashSet<ImageSlot> Custom = new();

        public Image? Get(ImageSlot slot) => slot switch
        {
            ImageSlot.Buds => Buds,
            ImageSlot.CaseOpen => CaseOpen,
            ImageSlot.CaseClosed => CaseClosed,
            _ => TrayPreview,
        };
    }

    const int MaxFrames = 300;
    const int FrameMaxSize = 320;
    static readonly Dictionary<string, Images> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static string Root => Path.Combine(AppSettings.Dir, "images");

    public static string FolderFor(DeviceProfile p) =>
        !string.IsNullOrWhiteSpace(p.ImageFolder) ? p.ImageFolder! : Path.Combine(Root, SafeName(p.DisplayName));

    static string SafeName(string s)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        return s.Trim().Length == 0 ? "AirPods" : s.Trim();
    }

    public static void EnsureFolder(DeviceProfile p)
    {
        try
        {
            string dir = FolderFor(p);
            Directory.CreateDirectory(Path.Combine(dir, "open"));
            File.WriteAllText(Path.Combine(dir, "README.txt"),
$@"Images for ""{p.DisplayName}"" in PodBridge. Easiest: choose them in PodBridge > Settings > Devices.
All optional; PNG with transparency looks best.

  buds.png         earbuds - while connected
  case.png         open case - when the case is opened nearby, and on the Connect card
  case-closed.png  closed case - while not connected
  tray.png         tray icon while this pair is connected (or tray.ico)
  open\            optional case-open animation: a PNG sequence (open_0001.png ...),
                   played once on the popup, then holds the last frame (AnimationFps in settings.json).
");
        }
        catch { }
    }

    public static Images For(DeviceProfile p)
    {
        string dir = FolderFor(p);
        string key = dir + "|" + p.ModelHex;
        if (Cache.TryGetValue(key, out var cached)) return cached;
        var img = Load(dir);
        AddBuiltIn(img, p.ModelHex);
        Cache[key] = img;
        return img;
    }

    // ---- Built-in images, by AirPods model ----------------------------------------------

    /// <summary>Embedded resource names, e.g. "PodBridge.Devices.2720\buds.png", keyed as "2720/buds.png".</summary>
    static readonly Lazy<Dictionary<string, string>> BuiltIn = new(() =>
        typeof(ImageStore).Assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith("PodBridge.Devices.", StringComparison.Ordinal))
            .ToDictionary(n => n["PodBridge.Devices.".Length..].Replace('\\', '/'), n => n, StringComparer.OrdinalIgnoreCase));

    /// <summary>Models that look the same share one set of built-in images.</summary>
    static readonly Dictionary<string, string> LooksLike = new(StringComparer.OrdinalIgnoreCase)
    {
        ["0F20"] = "0220",   // AirPods 2 → AirPods 1
        ["1B20"] = "1920",   // AirPods 4 (ANC) → AirPods 4
        ["0E20"] = "2420",   // AirPods Pro → Pro 2
        ["1420"] = "2420",   // AirPods Pro 2 (Lightning) → Pro 2 (USB-C)
        ["1F20"] = "0A20",   // AirPods Max (USB-C) → AirPods Max
    };

    static string? ImageModel(string? model) => model == null ? null : LooksLike.GetValueOrDefault(model, model);

    public static bool HasBuiltIn(string? model) =>
        ImageModel(model) is string m && BuiltIn.Value.Keys.Any(k => k.StartsWith(m + "/", StringComparison.OrdinalIgnoreCase));

    static void AddBuiltIn(Images r, string? model)
    {
        if (!HasBuiltIn(model)) return;
        model = ImageModel(model);
        r.Buds ??= LoadBuiltIn(model!, ImageSlot.Buds, 512);
        r.CaseOpen ??= LoadBuiltIn(model!, ImageSlot.CaseOpen, 512);
        r.CaseClosed ??= LoadBuiltIn(model!, ImageSlot.CaseClosed, 512);
        if (r.TrayPreview == null && r.Tray == null)
        {
            r.TrayPreview = LoadBuiltIn(model!, ImageSlot.Tray, 64);
            using var small = LoadBuiltIn(model!, ImageSlot.Tray, 32);
            if (small != null) r.Tray = TrayIcons.OwnedIcon(small);
        }
    }

    static Bitmap? LoadBuiltIn(string model, ImageSlot slot, int maxSize)
    {
        if (!BuiltIn.Value.TryGetValue($"{model}/{FileName(slot)}", out var name)) return null;
        try
        {
            using var s = typeof(ImageStore).Assembly.GetManifestResourceStream(name);
            if (s == null) return null;
            using var src = Image.FromStream(s);
            return Scale(src, maxSize);
        }
        catch { return null; }
    }

    public static void Reload()
    {
        foreach (var i in Cache.Values)
        {
            i.Buds?.Dispose();
            i.CaseOpen?.Dispose();
            i.CaseClosed?.Dispose();
            i.TrayPreview?.Dispose();
            i.Tray?.Dispose();
            foreach (var f in i.OpenFrames) f.Dispose();
        }
        Cache.Clear();
    }

    static Images Load(string dir)
    {
        var r = new Images();
        try
        {
            if (!Directory.Exists(dir)) return r;
            r.Buds = LoadScaled(Path.Combine(dir, FileName(ImageSlot.Buds)), 512);
            r.CaseOpen = LoadScaled(Path.Combine(dir, FileName(ImageSlot.CaseOpen)), 512);
            r.CaseClosed = LoadScaled(Path.Combine(dir, FileName(ImageSlot.CaseClosed)), 512);
            r.TrayPreview = LoadScaled(Path.Combine(dir, FileName(ImageSlot.Tray)), 64);
            r.Tray = LoadTray(dir);
            if (r.Buds != null) r.Custom.Add(ImageSlot.Buds);
            if (r.CaseOpen != null) r.Custom.Add(ImageSlot.CaseOpen);
            if (r.CaseClosed != null) r.Custom.Add(ImageSlot.CaseClosed);
            if (r.TrayPreview != null || r.Tray != null) r.Custom.Add(ImageSlot.Tray);
            string open = Path.Combine(dir, "open");
            if (Directory.Exists(open))
            {
                foreach (var f in Directory.GetFiles(open, "*.png").OrderBy(x => x, StringComparer.OrdinalIgnoreCase).Take(MaxFrames))
                {
                    var frame = LoadScaled(f, FrameMaxSize);
                    if (frame != null) r.OpenFrames.Add(frame);
                }
            }
            Log.Event($"Images for {Path.GetFileName(dir)}: earbuds {YesNo(r.Buds)}, open case {YesNo(r.CaseOpen)}, closed case {YesNo(r.CaseClosed)}, tray {YesNo(r.Tray)}, animation {r.OpenFrames.Count} frames.");
        }
        catch (Exception ex)
        {
            Log.Event($"Couldn't load images from {dir}: {ex.Message}");
        }
        return r;
    }

    static Bitmap? LoadScaled(string path, int maxSize)
    {
        if (!File.Exists(path)) return null;
        try
        {
            using var fs = File.OpenRead(path);
            using var src = Image.FromStream(fs);
            return Scale(src, maxSize);
        }
        catch (Exception ex)
        {
            Log.Event($"Couldn't read {path}: {ex.Message}");
            return null;
        }
    }

    static Bitmap Scale(Image src, int maxSize)
    {
        double scale = Math.Min(1.0, (double)maxSize / Math.Max(src.Width, src.Height));
        int w = Math.Max(1, (int)(src.Width * scale)), h = Math.Max(1, (int)(src.Height * scale));
        var bmp = new Bitmap(w, h);
        using var g = Graphics.FromImage(bmp);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(src, 0, 0, w, h);
        return bmp;
    }

    static Icon? LoadTray(string dir)
    {
        string ico = Path.Combine(dir, "tray.ico");
        if (File.Exists(ico))
        {
            try { return new Icon(ico, 32, 32); } catch { }
        }
        using var png = LoadScaled(Path.Combine(dir, "tray.png"), 32);
        return png == null ? null : TrayIcons.OwnedIcon(png);
    }

    static string YesNo(object? o) => o != null ? "yes" : "no";

    public static string FileName(ImageSlot slot) => slot switch
    {
        ImageSlot.Buds => "buds.png",
        ImageSlot.CaseOpen => "case.png",
        ImageSlot.CaseClosed => "case-closed.png",
        _ => "tray.png",
    };

    /// <summary>Copies an image into the pair's folder (converted to PNG). Returns an error message, or null.</summary>
    public static string? SetImage(DeviceProfile p, ImageSlot slot, string sourcePath)
    {
        try
        {
            EnsureFolder(p);
            int max = slot == ImageSlot.Tray ? 256 : 1024;
            using var bmp = LoadScaled(sourcePath, max);
            if (bmp == null) return "That file couldn't be read as an image.";
            string dest = Path.Combine(FolderFor(p), FileName(slot));
            Reload(); // release any cached copies before overwriting
            bmp.Save(dest, System.Drawing.Imaging.ImageFormat.Png);
            if (slot == ImageSlot.Tray)
            {
                string ico = Path.Combine(FolderFor(p), "tray.ico");
                if (File.Exists(ico)) File.Delete(ico);
            }
            Log.Event($"{p.DisplayName}: {FileName(slot)} set from {Path.GetFileName(sourcePath)}.");
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    public static void RemoveImage(DeviceProfile p, ImageSlot slot)
    {
        try
        {
            Reload();
            string dir = FolderFor(p);
            string file = Path.Combine(dir, FileName(slot));
            if (File.Exists(file)) File.Delete(file);
            if (slot == ImageSlot.Tray && File.Exists(Path.Combine(dir, "tray.ico"))) File.Delete(Path.Combine(dir, "tray.ico"));
            Log.Event($"{p.DisplayName}: removed {FileName(slot)}.");
        }
        catch (Exception ex)
        {
            Log.Event($"Couldn't remove image: {ex.Message}");
        }
    }
}

internal enum ImageSlot { Buds, CaseOpen, CaseClosed, Tray }
