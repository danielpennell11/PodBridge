using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace PodBridge;

/// <summary>
/// Draws the connected pair's tray icon with its battery level on it, in one of a few styles:
///   Bar     the AirPods with a thin battery bar underneath
///   Ring    the AirPods inside a ring that empties as the battery runs down
///   Number  just the percentage, as large as fits
///   Low     the AirPods as usual, plus a red dot once the battery is low
/// The level shown is the lower of the two buds. Charging is green, low is red.
/// </summary>
internal static class TrayBattery
{
    public static readonly string[] Styles = { "Bar", "Ring", "Number", "Low" };
    public const string DefaultStyle = "Ring";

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

    public static Bitmap Render(Image art, int size, string style, int pct, bool charging, int lowAt)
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

        switch (style)
        {
            default: // Ring
            {
                float stroke = Math.Max(1.5f, 1.6f * s);
                var ring = new RectangleF(stroke / 2, stroke / 2, size - stroke, size - stroke);
                using (var track = new Pen(Color.FromArgb(70, Ink), stroke)) g.DrawEllipse(track, ring);
                using (var arc = new Pen(level, stroke) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    if (pct > 0) g.DrawArc(arc, ring, -90, 360f * Math.Clamp(pct, 0, 100) / 100f);
                float inner = size * 0.58f;
                Fit(g, art, new RectangleF((size - inner) / 2, (size - inner) / 2, inner, inner));
                break;
            }
            case "Number":
            {
                string text = pct.ToString();
                using var path = new GraphicsPath();
                using var family = new FontFamily("Segoe UI");
                path.AddString(text, family, (int)FontStyle.Bold, 100, PointF.Empty, StringFormat.GenericTypographic);
                var b = path.GetBounds();
                float k = Math.Min((size - 0.5f) / b.Width, size * 0.78f / b.Height);
                using var m = new Matrix();
                m.Translate((size - b.Width * k) / 2 - b.X * k, (size - b.Height * k) / 2 - b.Y * k);
                m.Scale(k, k);
                path.Transform(m);
                using var brush = new SolidBrush(charging || low ? level : Ink);
                g.FillPath(brush, path);
                break;
            }
            case "Low":
            {
                Fit(g, art, new RectangleF(0, 0, size, size));
                if (low || charging)
                {
                    float d = Math.Max(5f, 6.5f * s);
                    var dot = new RectangleF(size - d, size - d, d, d);
                    // punch a little gap around the dot so it reads against the art
                    var old = g.CompositingMode;
                    g.CompositingMode = CompositingMode.SourceCopy;
                    using (var clear = new SolidBrush(Color.Transparent))
                        g.FillEllipse(clear, RectangleF.Inflate(dot, s, s));
                    g.CompositingMode = old;
                    using var b = new SolidBrush(level);
                    g.FillEllipse(b, dot);
                }
                break;
            }
            case "Bar":
            {
                float barH = Math.Max(2f, 2.4f * s), gap = Math.Max(1f, 1.4f * s);
                Fit(g, art, new RectangleF(0, 0, size, size - barH - gap));
                var track = new RectangleF(1.5f * s, size - barH, size - 3f * s, barH);
                Draw.FillRounded(g, Color.FromArgb(70, Ink), track, barH / 2);
                float w = Math.Max(barH, track.Width * Math.Clamp(pct, 0, 100) / 100f);
                Draw.FillRounded(g, level, new RectangleF(track.X, track.Y, w, barH), barH / 2);
                break;
            }
        }
        return bmp;
    }

    static void Fit(Graphics g, Image art, RectangleF box)
    {
        float k = Math.Min(box.Width / art.Width, box.Height / art.Height);
        float w = art.Width * k, h = art.Height * k;
        g.DrawImage(art, box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
    }
}
