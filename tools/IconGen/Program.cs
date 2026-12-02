using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

// PodBridge app icon, in the style of Apple's own icons: a continuous-corner "squircle" tile with a deep blue
// gradient and a glassy rim, holding an illustrated pair of AirPods Pro (glossy white, soft silicone tips,
// dark grille, specular highlights) that casts a soft shadow. Tiny sizes drop the detail and keep the silhouette.
//
//   dotnet run --project tools/IconGen -- <repo root>
string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
if (args.Length > 0) root = args[0];

var sizes = new[] { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
var pngs = sizes.Select(s => (s, bytes: Png(Render(s)))).ToList();
Render(512).Save(Path.Combine(root, "Assets", "app.png"), ImageFormat.Png);
if (args.Length > 1) Render(1024).Save(args[1], ImageFormat.Png);   // optional large preview
WriteIco(Path.Combine(root, "PodBridge.ico"), pngs);
Console.WriteLine("Wrote Assets/app.png and PodBridge.ico in " + root);

static Bitmap Render(int size)
{
    var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
    using var g = Graphics.FromImage(bmp);
    g.SmoothingMode = SmoothingMode.AntiAlias;
    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
    g.CompositingQuality = CompositingQuality.HighQuality;
    g.ScaleTransform(size / 1024f, size / 1024f);
    bool tiny = size <= 32;

    // ---- tile -------------------------------------------------------------------------------
    float m = tiny ? 16 : 40;
    var tile = new RectangleF(m, m, 1024 - 2 * m, 1024 - 2 * m);
    using var tilePath = Squircle(tile);
    if (!tiny)
    {
        // soft drop shadow under the tile
        for (int i = 10; i >= 1; i--)
        {
            using var sp = Squircle(new RectangleF(tile.X + i * 0.6f, tile.Y + 6 + i * 1.6f, tile.Width - i * 1.2f, tile.Height));
            using var sb = new SolidBrush(Color.FromArgb(7, 0, 20, 60));
            g.FillPath(sb, sp);
        }
    }
    using (var bg = new LinearGradientBrush(tile, Color.FromArgb(0x5C, 0xC8, 0xFF), Color.FromArgb(0x0A, 0x4F, 0xE0), 90f))
    {
        bg.InterpolationColors = new ColorBlend
        {
            Colors = new[] { Color.FromArgb(0x6E, 0xD3, 0xFF), Color.FromArgb(0x1E, 0x8B, 0xFF), Color.FromArgb(0x0B, 0x4C, 0xD8) },
            Positions = new[] { 0f, 0.55f, 1f },
        };
        g.FillPath(bg, tilePath);
    }
    g.SetClip(tilePath);
    if (!tiny)
    {
        // light falling from above, pooling behind the AirPods
        Glow(g, new RectangleF(150, 120, 724, 640), Color.FromArgb(95, 255, 255, 255));
        // faint floor reflection at the bottom
        Glow(g, new RectangleF(200, 760, 624, 300), Color.FromArgb(40, 0, 20, 90));
    }

    // ---- AirPods ----------------------------------------------------------------------------
    // left bud (eartip pointing left) and its mirror image, leaning toward each other
    const float budW = 360, budH = 620;
    float k = tiny ? 0.98f : 1f;
    float spread = tiny ? 205f : 178f;
    var placements = new[] { (cx: 512 - spread, flip: false), (cx: 512 + spread, flip: true) };
    if (!tiny)
    {
        // contact shadow beneath the pair
        for (int i = 0; i < 14; i++)
        {
            float w = 470 - i * 18, h = 70 - i * 3.5f;
            using var sb = new SolidBrush(Color.FromArgb(10, 0, 18, 70));
            g.FillEllipse(sb, 512 - w / 2, 850 - h / 2, w, h);
        }
    }
    foreach (var (cx, flip) in placements)
    {
        var st = g.Save();
        g.TranslateTransform(cx, 512 + 10);
        g.ScaleTransform(flip ? -k : k, k);
        g.RotateTransform(-7);                   // heads lean out, stems toward the middle
        g.TranslateTransform(-budW / 2, -budH / 2);
        DrawBud(g, tiny);
        g.Restore(st);
    }

    // ---- glass rim -------------------------------------------------------------------------
    g.ResetClip();
    if (!tiny)
    {
        using var rim = new LinearGradientBrush(tile, Color.FromArgb(170, 255, 255, 255), Color.FromArgb(25, 255, 255, 255), 90f);
        using var rimPen = new Pen(rim, 5f);
        using var inner = Squircle(RectangleF.Inflate(tile, -3, -3));
        g.DrawPath(rimPen, inner);
        using var edge = new Pen(Color.FromArgb(60, 0, 30, 110), 2f);
        g.DrawPath(edge, tilePath);
    }
    return bmp;
}

// One AirPod Pro, eartip toward -x, in a 360 x 620 box: round head on top, stem dropping from its inner side.
static void DrawBud(Graphics g, bool tiny)
{
    using var head = new GraphicsPath();
    head.AddEllipse(60, 40, 300, 280);
    using var neck = new GraphicsPath();
    neck.AddEllipse(208, 222, 128, 150);
    using var stem = new GraphicsPath();
    stem.AddLine(222, 270, 330, 270);
    stem.AddBezier(330, 270, 326, 380, 318, 480, 312, 560);
    stem.AddBezier(312, 560, 309, 604, 238, 604, 236, 560);
    stem.AddBezier(236, 560, 232, 480, 226, 380, 222, 270);
    stem.CloseFigure();

    using var body = new Region(head);
    body.Union(neck);
    body.Union(stem);

    var bounds = new RectangleF(40, 30, 320, 590);
    var outer = g.Clip;
    var st = g.Save();
    g.IntersectClip(body);
    if (tiny)
    {
        g.FillRectangle(Brushes.White, bounds);
    }
    else
    {
        // porcelain white, a little cooler on the shadow side
        using (var b = new LinearGradientBrush(bounds, Color.White, Color.FromArgb(0xC8, 0xD2, 0xE2), 18f))
        {
            b.InterpolationColors = new ColorBlend
            {
                Colors = new[] { Color.White, Color.FromArgb(0xF3, 0xF6, 0xFA), Color.FromArgb(0xC9, 0xD3, 0xE3) },
                Positions = new[] { 0f, 0.55f, 1f },
            };
            g.FillRectangle(b, bounds);
        }
        // underside of the head in shade, sky-blue bounce light along the far edge
        Glow(g, new RectangleF(70, 230, 260, 140), Color.FromArgb(70, 0x7E, 0x90, 0xAE));
        Glow(g, new RectangleF(300, 120, 120, 500), Color.FromArgb(55, 0x6A, 0xB8, 0xFF));
        // specular highlights: a soft dome on the head and a long streak down the stem
        Glow(g, new RectangleF(110, 60, 170, 110), Color.FromArgb(255, 255, 255, 255));
        var streakRect = new RectangleF(246, 300, 12, 240);
        using (var streak = Rounded(streakRect, 6))
        using (var sb = new LinearGradientBrush(new RectangleF(streakRect.X, streakRect.Y - 1, streakRect.Width, streakRect.Height + 2),
                                                Color.FromArgb(150, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f))
            g.FillPath(sb, streak);
    }
    g.Restore(st);
    g.Clip = outer;

    // dark grille on the top of the head
    var gs = g.Save();
    g.TranslateTransform(232, 112);
    g.RotateTransform(-28);
    using (var grille = Rounded(new RectangleF(-66, -24, 132, 48), 24))
    {
        using var gb = new LinearGradientBrush(new RectangleF(-66, -24, 132, 48), Color.FromArgb(0x4A, 0x50, 0x5E), Color.FromArgb(0x1C, 0x1F, 0x27), 90f);
        g.FillPath(tiny ? new SolidBrush(Color.FromArgb(0x3A, 0x40, 0x4E)) : gb, grille);
    }
    g.Restore(gs);

    // silicone eartip on the ear side, with the dark nozzle
    var es = g.Save();
    g.TranslateTransform(78, 205);
    g.RotateTransform(-12);
    var tipRect = new RectangleF(-56, -84, 112, 168);
    using (var tip = new GraphicsPath())
    {
        tip.AddEllipse(tipRect);
        if (tiny)
        {
            g.FillPath(Brushes.White, tip);
        }
        else
        {
            using var tb = new PathGradientBrush(tip)
            {
                CenterPoint = new PointF(-6, -24),
                CenterColor = Color.FromArgb(0xFF, 0xFF, 0xFF),
                SurroundColors = new[] { Color.FromArgb(0xD5, 0xDC, 0xE7) },
            };
            g.FillPath(tb, tip);
            using var lip = new Pen(Color.FromArgb(45, 0x6C, 0x78, 0x8E), 2.5f);
            g.DrawEllipse(lip, tipRect);
        }
    }
    using (var nozzle = new SolidBrush(Color.FromArgb(tiny ? 0 : 150, 0x5A, 0x62, 0x72)))
        g.FillEllipse(nozzle, -40, -22, 18, 44);
    g.Restore(es);

    if (!tiny)
    {
        // mic slot near the foot of the stem
        using var mic = Rounded(new RectangleF(250, 520, 48, 15), 7.5f);
        using var mb = new SolidBrush(Color.FromArgb(0x3A, 0x3F, 0x4C));
        g.FillPath(mb, mic);
    }
}

/// <summary>A soft radial glow: full colour in the middle fading to transparent at the edge of the ellipse.</summary>
static void Glow(Graphics g, RectangleF r, Color c)
{
    using var p = new GraphicsPath();
    p.AddEllipse(r);
    using var b = new PathGradientBrush(p) { CenterColor = c, SurroundColors = new[] { Color.FromArgb(0, c) } };
    g.FillPath(b, p);
}

/// <summary>Apple's continuous-corner tile: a superellipse |x|^5 + |y|^5 = 1 rather than circular corners.</summary>
static GraphicsPath Squircle(RectangleF r)
{
    const int n = 256;
    const double e = 5.0;
    var pts = new PointF[n];
    float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2, a = r.Width / 2, b = r.Height / 2;
    for (int i = 0; i < n; i++)
    {
        double t = 2 * Math.PI * i / n;
        double c = Math.Cos(t), s = Math.Sin(t);
        pts[i] = new PointF(cx + (float)(a * Math.Sign(c) * Math.Pow(Math.Abs(c), 2 / e)),
                            cy + (float)(b * Math.Sign(s) * Math.Pow(Math.Abs(s), 2 / e)));
    }
    var p = new GraphicsPath();
    p.AddPolygon(pts);
    return p;
}

static GraphicsPath Rounded(RectangleF r, float radius)
{
    var p = new GraphicsPath();
    float d = radius * 2;
    p.AddArc(r.X, r.Y, d, d, 180, 90);
    p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
    p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
    p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
    p.CloseFigure();
    return p;
}

static byte[] Png(Bitmap b) { using var ms = new MemoryStream(); b.Save(ms, ImageFormat.Png); return ms.ToArray(); }

static void WriteIco(string path, List<(int size, byte[] bytes)> images)
{
    using var w = new BinaryWriter(File.Create(path));
    w.Write((short)0); w.Write((short)1); w.Write((short)images.Count);
    int offset = 6 + 16 * images.Count;
    foreach (var (size, bytes) in images)
    {
        w.Write((byte)(size >= 256 ? 0 : size)); w.Write((byte)(size >= 256 ? 0 : size));
        w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
        w.Write(bytes.Length); w.Write(offset);
        offset += bytes.Length;
    }
    foreach (var (_, bytes) in images) w.Write(bytes);
}
