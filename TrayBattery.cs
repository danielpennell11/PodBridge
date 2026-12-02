using System.Drawing.Drawing2D;

namespace PodBridge;

/// <summary>
/// Draws the connected pair's tray icon with its battery level on it: the AirPods inside a ring that
/// empties clockwise as the battery runs down (the user's pick from Bar / Ring / Number / Low-dot concepts).
/// The level shown is the lower of the two buds. Charging is green, low is red.
/// </summary>
internal static class TrayBattery
{
    internal static bool? ForceDarkTaskbar;   // for previews
    static Color Ink => (ForceDarkTaskbar ?? Theme.TaskbarDark) ? Color.White : Color.FromArgb(28, 28, 30);
    static readonly Color Green = Color.FromArgb(0x30, 0xD1, 0x58);
    static readonly Color Red = Color.FromArgb(0xFF, 0x45, 0x3A);

    /// <summary>The level to show: the lower bud, preferring buds that aren't charging.</summary>
    public static (int pct, bool charging)? Level(ProximityMessage? m)
    {
        if (m == null) return null;
        var buds = new List<(int v, bool c)>();
        if (m.Left is int l) buds.Add((l, m.LeftCharging));
        if (m.Right is int r) buds.Add((r, m.RightCharging));
        if (buds.Count == 0) return null;
        var pick = buds.Where(b => !b.c).DefaultIfEmpty(buds.MinBy(b => b.v)).MinBy(b => b.v);
        return (pick.v, buds.All(b => b.c));
    }

    public static Bitmap Render(Image art, int size, int pct, bool charging, int lowAt)
    {
        bool low = !charging && pct <= lowAt;
        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.Clear(Color.Transparent);
        Color level = charging ? Green : low ? Red : Ink;
        float s = size / 16f;

        float stroke = Math.Max(1.5f, 1.6f * s);
        var ring = new RectangleF(stroke / 2, stroke / 2, size - stroke, size - stroke);
        using (var track = new Pen(Color.FromArgb(70, Ink), stroke)) g.DrawEllipse(track, ring);
        using (var arc = new Pen(level, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            if (pct > 0) g.DrawArc(arc, ring, -90, 360f * Math.Clamp(pct, 0, 100) / 100f);
        float inner = size * 0.58f;
        Fit(g, art, new RectangleF((size - inner) / 2, (size - inner) / 2, inner, inner));
        return bmp;
    }

    static void Fit(Graphics g, Image art, RectangleF box)
    {
        float k = Math.Min(box.Width / art.Width, box.Height / art.Height);
        float w = art.Width * k, h = art.Height * k;
        g.DrawImage(art, box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
    }
}
