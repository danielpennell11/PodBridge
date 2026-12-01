using System.Drawing.Drawing2D;
using System.Globalization;

namespace PodBridge;

/// <summary>
/// Line icons on a 24×24 grid, written as SVG path data (M, L, A, Z; absolute only) so they match
/// Switchboard's icon set. Drawn as round-capped strokes.
/// </summary>
internal static class Glyphs
{
    public const string Gear = "M12,9 A3,3 0 1 1 12,15 A3,3 0 1 1 12,9 Z M12,2 L12,4.5 M12,19.5 L12,22 M2,12 L4.5,12 M19.5,12 L22,12 M4.93,4.93 L6.7,6.7 M17.3,17.3 L19.07,19.07 M4.93,19.07 L6.7,17.3 M17.3,6.7 L19.07,4.93 M12,6 A6,6 0 1 1 12,18 A6,6 0 1 1 12,6 Z";
    public const string Info = "M12,2 A10,10 0 1 1 12,22 A10,10 0 1 1 12,2 Z M12,16 L12,12 M12,8 L12.01,8";
    public const string Sliders = "M4,21 L4,14 M4,10 L4,3 M12,21 L12,12 M12,8 L12,3 M20,21 L20,16 M20,12 L20,3 M1,14 L7,14 M9,8 L15,8 M17,16 L23,16";
    public const string Bolt = "M13,2 L4,14 L12,14 L11,22 L20,10 L12,10 Z";
    public const string Nearby = "M12,12 L12.01,12 M8.46,8.46 A5,5 0 0 0 8.46,15.54 M15.54,8.46 A5,5 0 0 1 15.54,15.54 M5.64,5.64 A9,9 0 0 0 5.64,18.36 M18.36,5.64 A9,9 0 0 1 18.36,18.36";
    public const string Buds = "M7,3 A3.5,3.5 0 1 0 7,10 A3.5,3.5 0 1 0 7,3 Z M9.5,7.5 L9.5,20 M17,3 A3.5,3.5 0 1 1 17,10 A3.5,3.5 0 1 1 17,3 Z M14.5,7.5 L14.5,20";

    static readonly Dictionary<string, List<PointF[]>> Cache = new();

    /// <summary>Strokes <paramref name="path"/> scaled into <paramref name="box"/>.</summary>
    public static void Draw(Graphics g, string path, RectangleF box, Color color, float strokeOn24 = 2f)
    {
        if (!Cache.TryGetValue(path, out var lines)) Cache[path] = lines = Parse(path);
        float k = Math.Min(box.Width, box.Height) / 24f;
        using var pen = new Pen(color, Math.Max(1f, strokeOn24 * k))
        {
            StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round,
        };
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        foreach (var pts in lines)
        {
            var p = pts.Select(q => new PointF(box.X + q.X * k, box.Y + q.Y * k)).ToArray();
            if (p.Length == 1 || (p.Length == 2 && Dist(p[0], p[1]) < 0.5f))
            {
                float r = pen.Width / 2f;
                using var b = new SolidBrush(color);
                g.FillEllipse(b, p[0].X - r, p[0].Y - r, r * 2, r * 2);
            }
            else g.DrawLines(pen, p);
        }
        g.Restore(state);
    }

    /// <summary>A white glyph on a rounded, gradient-filled tile (sidebar and About icons).</summary>
    public static void Tile(Graphics g, RectangleF r, string path, Color top, Color bottom, float glyphFraction = 0.6f)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var gp = global::PodBridge.Draw.Rounded(r, r.Width * 0.23f))
        using (var br = new LinearGradientBrush(new RectangleF(r.X, r.Y - 1, r.Width, r.Height + 2), top, bottom, 90f))
            g.FillPath(br, gp);
        float s = r.Width * glyphFraction;
        Draw(g, path, new RectangleF(r.X + (r.Width - s) / 2, r.Y + (r.Height - s) / 2, s, s), Color.White, 2.2f);
        g.Restore(state);
    }

    static float Dist(PointF a, PointF b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    static List<PointF[]> Parse(string d)
    {
        var tokens = d.Replace(",", " ").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var result = new List<PointF[]>();
        var cur = new List<PointF>();
        PointF pos = default, start = default;
        int i = 0;
        float N() => float.Parse(tokens[i++], CultureInfo.InvariantCulture);
        void Flush() { if (cur.Count > 0) result.Add(cur.ToArray()); cur = new List<PointF>(); }

        while (i < tokens.Length)
        {
            string t = tokens[i];
            char cmd = t[0];
            if (char.IsLetter(cmd)) { tokens[i] = t[1..]; if (tokens[i].Length == 0) i++; }
            switch (cmd)
            {
                case 'M':
                    Flush();
                    pos = start = new PointF(N(), N());
                    cur.Add(pos);
                    break;
                case 'L':
                    pos = new PointF(N(), N());
                    cur.Add(pos);
                    break;
                case 'A':
                {
                    float rx = N(), ry = N(), rot = N(); bool large = N() != 0, sweep = N() != 0;
                    var end = new PointF(N(), N());
                    cur.AddRange(Arc(pos, end, rx, ry, rot, large, sweep));
                    pos = end;
                    break;
                }
                case 'Z':
                    cur.Add(start);
                    pos = start;
                    Flush();
                    break;
                default:
                    i++;
                    break;
            }
        }
        Flush();
        return result;
    }

    /// <summary>SVG endpoint arc → points (rotation ignored; all icons use 0).</summary>
    static IEnumerable<PointF> Arc(PointF p1, PointF p2, float rx, float ry, float rot, bool large, bool sweep)
    {
        double x1 = p1.X, y1 = p1.Y, x2 = p2.X, y2 = p2.Y;
        double dx = (x1 - x2) / 2, dy = (y1 - y2) / 2;
        double lambda = dx * dx / (rx * rx) + dy * dy / (ry * ry);
        double Rx = rx, Ry = ry;
        if (lambda > 1) { Rx *= Math.Sqrt(lambda); Ry *= Math.Sqrt(lambda); }
        double num = Rx * Rx * Ry * Ry - Rx * Rx * dy * dy - Ry * Ry * dx * dx;
        double den = Rx * Rx * dy * dy + Ry * Ry * dx * dx;
        double coef = (large != sweep ? 1 : -1) * Math.Sqrt(Math.Max(0, num / den));
        double cxp = coef * Rx * dy / Ry, cyp = -coef * Ry * dx / Rx;
        double cx = cxp + (x1 + x2) / 2, cy = cyp + (y1 + y2) / 2;
        double a1 = Math.Atan2((y1 - cy) / Ry, (x1 - cx) / Rx);
        double a2 = Math.Atan2((y2 - cy) / Ry, (x2 - cx) / Rx);
        double delta = a2 - a1;
        if (sweep && delta < 0) delta += 2 * Math.PI;
        if (!sweep && delta > 0) delta -= 2 * Math.PI;
        int steps = Math.Max(8, (int)(Math.Abs(delta) / (Math.PI / 24)));
        for (int s = 1; s <= steps; s++)
        {
            double a = a1 + delta * s / steps;
            yield return new PointF((float)(cx + Rx * Math.Cos(a)), (float)(cy + Ry * Math.Sin(a)));
        }
    }
}

/// <summary>The app icon (Assets/app.png, embedded), for the Settings sidebar and About page.</summary>
internal static class AppArt
{
    static Image? _icon;
    static bool _loaded;

    public static Image? Icon
    {
        get
        {
            if (_loaded) return _icon;
            _loaded = true;
            try
            {
                using var s = typeof(AppArt).Assembly.GetManifestResourceStream("PodBridge.app.png");
                if (s != null) _icon = Image.FromStream(s);
            }
            catch { }
            return _icon;
        }
    }

    public static void DrawIcon(Graphics g, RectangleF r)
    {
        if (Icon == null) return;
        var state = g.Save();
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(Icon, r);
        g.Restore(state);
    }
}
