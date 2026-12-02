using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

// PodBridge app icon: a glossy blue rounded square (same family as Switchboard's) with a pair of white AirPods.
string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
if (args.Length > 0) root = args[0];

var sizes = new[] { 16, 20, 24, 32, 40, 48, 64, 128, 256 };
var pngs = sizes.Select(s => (s, bytes: Png(Render(s)))).ToList();
Render(512).Save(Path.Combine(root, "Assets", "app.png"), ImageFormat.Png);
WriteIco(Path.Combine(root, "PodBridge.ico"), pngs);
Console.WriteLine("Wrote Assets/app.png and PodBridge.ico in " + root);

static Bitmap Render(int size)
{
    var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
    using var g = Graphics.FromImage(bmp);
    g.SmoothingMode = SmoothingMode.AntiAlias;
    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
    g.ScaleTransform(size / 256f, size / 256f);
    bool tiny = size <= 24;

    // Tile: rounded square with a little margin, like Windows 11 app icons.
    var tile = new RectangleF(tiny ? 8 : 16, tiny ? 8 : 16, tiny ? 240 : 224, tiny ? 240 : 224);
    using var tilePath = Rounded(tile, tile.Width * 0.225f);
    if (!tiny)
    {
        // soft drop shadow
        for (int i = 6; i >= 1; i--)
        {
            using var sp = Rounded(new RectangleF(tile.X, tile.Y + 3 + i, tile.Width, tile.Height), tile.Width * 0.225f);
            using var sb = new SolidBrush(Color.FromArgb(10, 0, 30, 80));
            g.FillPath(sb, sp);
        }
    }
    using (var bg = new LinearGradientBrush(tile, Color.FromArgb(0x6C, 0xD4, 0xFF), Color.FromArgb(0x0A, 0x6C, 0xF0), 90f))
        g.FillPath(bg, tilePath);
    if (!tiny)
    {
        // glossy sheen on the top half
        var gloss = new RectangleF(tile.X, tile.Y, tile.Width, tile.Height * 0.55f);
        g.SetClip(tilePath);
        using var gb = new LinearGradientBrush(gloss, Color.FromArgb(60, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f);
        g.FillEllipse(gb, tile.X - 40, tile.Y - tile.Height * 0.55f, tile.Width + 80, tile.Height * 1.05f);
        g.ResetClip();
        using var edge = new Pen(Color.FromArgb(40, 0, 40, 120), 1.5f);
        g.DrawPath(edge, tilePath);
    }

    // Two AirPods, mirrored, leaning outwards.
    float scale = tiny ? 1.18f : 1f;
    DrawBud(g, 128 - 34 * scale, 132, scale, mirror: false, tiny);
    DrawBud(g, 128 + 34 * scale, 132, scale, mirror: true, tiny);
    return bmp;
}

static void DrawBud(Graphics g, float cx, float cy, float s, bool mirror, bool tiny)
{
    var state = g.Save();
    g.TranslateTransform(cx, cy);
    g.ScaleTransform(mirror ? -s : s, s);
    g.RotateTransform(-6);

    using var bud = new GraphicsPath();
    // head: a round earbud, its speaker side facing inward
    bud.AddEllipse(-30, -66, 58, 54);
    // stem: long rounded bar dropping from the head
    bud.AddPath(Rounded(new RectangleF(-2, -40, 26, 106), 13), false);
    bud.FillMode = FillMode.Winding;

    if (!tiny)
    {
        var st2 = g.Save();
        g.TranslateTransform(0, 5);
        using var sh = new SolidBrush(Color.FromArgb(55, 0, 35, 110));
        g.FillPath(sh, bud);
        g.Restore(st2);
    }
    using (var fill = new LinearGradientBrush(new RectangleF(-30, -66, 60, 132), Color.White, Color.FromArgb(0xE4, 0xEE, 0xFA), 90f))
        g.FillPath(fill, bud);

    if (!tiny)
    {
        // speaker mesh: a small grey oval low on the outer edge of the head
        using var grille = new SolidBrush(Color.FromArgb(0x6E, 0x7C, 0x93));
        var gs = g.Save();
        g.TranslateTransform(-19, -31);
        g.RotateTransform(-35);
        g.FillEllipse(grille, -8, -4.5f, 16, 9);
        g.Restore(gs);
        // mic slot at the bottom of the stem
        using var mic = new SolidBrush(Color.FromArgb(0x9A, 0xA8, 0xBC));
        g.FillEllipse(mic, 6, 52, 10, 8);
    }
    g.Restore(state);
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
