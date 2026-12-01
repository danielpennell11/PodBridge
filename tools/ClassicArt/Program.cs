using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Text.Json;

// AirPods (1st/2nd generation) in PodBridge's line style, drawn as 2D vector paths: the J-shaped bud
// (a head cantilevered out from the top of a straight stem) is hard to get right from blended 3D shapes.
//
//   dotnet run --project tools/ClassicArt -- <out dir, e.g. Assets/Devices/0220> [open-case render + .json]
//
// Writes buds.png and tray.png. Given the bud-less open-case render from tools/Renders/airpods.py and its
// .json (where the case's front top edge landed), also writes case.png with the buds standing in it.

string outDir = args.Length > 0 ? args[0] : ".";
Directory.CreateDirectory(outDir);

// Line style, matching tools/Renders/airpods.py "line": white fill, faint shade, grey details, dark outline.
var Fill = Color.White;
var Shade = Color.FromArgb(237, 239, 244);
var Detail = Color.FromArgb(102, 107, 122);
var Ink = Color.FromArgb(26, 28, 36);

// Pair of buds in design units (one bud is about 365 wide and 810 tall); heads point outward.
const float MirrorX = 438f;
var pairBounds = RectangleF.FromLTRB(55, 95, 2 * MirrorX - 55, 905);

Save(DrawPair(800, 860, 0.90f), Path.Combine(outDir, "buds.png"));
Save(DrawPair(230, 256, 0.96f), Path.Combine(outDir, "tray.png"));

if (args.Length > 1)
{
    using var caseImg = new Bitmap(args[1]);
    var info = JsonSerializer.Deserialize<Dictionary<string, double>>(File.ReadAllText(Path.ChangeExtension(args[1], ".json")))!;
    // Like Apple's photo: buds stand upright above the open case, stems ending just at its front edge.
    float caseW = (float)(info["right"] - info["left"]);
    float k = caseW * 0.64f / pairBounds.Width;
    float cx = (float)(info["left"] + info["right"]) / 2;
    float bottom = (float)info["top"] + caseW * 0.015f;
    float budsTop = bottom - pairBounds.Height * k;
    // grow the canvas upward (and sideways, to stay square-ish) so the heads fit
    int extra = (int)Math.Ceiling(Math.Max(0, caseImg.Height * 0.04f - budsTop));
    int side = extra / 2;
    using var canvas = new Bitmap(caseImg.Width + side * 2, caseImg.Height + extra, PixelFormat.Format32bppArgb);
    using (var g = Graphics.FromImage(canvas))
    {
        Hq(g);
        g.DrawImage(caseImg, side, extra, caseImg.Width, caseImg.Height);
        g.TranslateTransform(side + cx - (pairBounds.Left + pairBounds.Width / 2) * k, extra + bottom - pairBounds.Bottom * k);
        g.ScaleTransform(k, k);
        DrawBuds(g, 2.0f / k);
    }
    Save(new Bitmap(canvas), Path.Combine(outDir, "case.png"));
}
Console.WriteLine("Wrote classic AirPods art to " + outDir);

Bitmap DrawPair(int w, int h, float fill)
{
    var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
    using var g = Graphics.FromImage(bmp);
    Hq(g);
    float k = Math.Min(w * fill / pairBounds.Width, h * fill / pairBounds.Height);
    g.TranslateTransform(w / 2f - (pairBounds.Left + pairBounds.Width / 2) * k, h / 2f - (pairBounds.Top + pairBounds.Height / 2) * k);
    g.ScaleTransform(k, k);
    DrawBuds(g, Math.Max(1.3f, 1.6f * w / 800f) / k);
    return bmp;
}

void DrawBuds(Graphics g, float line)
{
    DrawBud(g, line);                              // left bud: head points left
    var st = g.Save();
    g.TranslateTransform(2 * MirrorX, 0);
    g.ScaleTransform(-1, 1);                        // right bud: mirror image
    DrawBud(g, line);
    g.Restore(st);
}

// One left bud in design units: stem 292..418 wide, 95 (top of head) to 905 (foot of the stem).
void DrawBud(Graphics g, float line)
{
    using var body = new GraphicsPath();
    body.StartFigure();
    body.AddLine(292, 888, 292, 470);
    body.AddBezier(292, 470, 292, 430, 278, 414, 238, 410);           // stem curves into the head's underside
    body.AddBezier(238, 410, 150, 404, 86, 372, 64, 300);             // underside out to the speaker end
    body.AddBezier(64, 300, 50, 252, 48, 182, 64, 142);               // speaker face
    body.AddBezier(64, 142, 92, 100, 170, 86, 245, 94);               // top of the head
    body.AddBezier(245, 94, 345, 104, 414, 168, 418, 285);            // round shoulder down into the stem
    body.AddLine(418, 285, 418, 888);
    body.AddBezier(418, 888, 418, 901, 410, 906, 398, 906);           // squared-off foot with soft corners
    body.AddLine(398, 906, 312, 906);
    body.AddBezier(312, 906, 300, 906, 292, 901, 292, 888);
    body.CloseFigure();

    using (var b = new SolidBrush(Fill)) g.FillPath(b, body);

    // soft shading: the far side of the stem and the underside of the head
    var clip = g.Save();
    g.SetClip(body);
    using (var b = new SolidBrush(Shade))
    {
        // far side of the stem, from just under the shoulder down
        using var side = new GraphicsPath();
        side.AddBezier(398, 300, 402, 330, 400, 360, 396, 400);
        side.AddLine(396, 400, 396, 900);
        side.AddLine(396, 900, 440, 900);
        side.AddLine(440, 900, 440, 300);
        side.CloseFigure();
        g.FillPath(b, side);
        // a thin crescent along the head's underside, following the outline
        using var under = new GraphicsPath();
        under.AddBezier(60, 286, 86, 352, 150, 388, 236, 393);
        under.AddBezier(236, 393, 262, 395, 282, 405, 290, 430);
        under.AddLine(290, 430, 290, 470);
        under.AddLine(290, 470, 40, 470);
        under.AddLine(40, 470, 40, 286);
        under.CloseFigure();
        g.FillPath(b, under);
        g.FillRectangle(b, 280, 876, 150, 40);                        // steel tip
    }
    g.Restore(clip);

    using var ink = new Pen(Ink, line) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
    using var thin = new Pen(Detail, line * 0.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
    using var faint = new Pen(Color.FromArgb(205, 209, 218), line * 0.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round };

    // edge of the speaker face, the seam where the steel tip starts
    g.DrawBezier(faint, 82, 150, 70, 190, 70, 250, 84, 292);
    g.DrawLine(thin, 296, 876, 414, 876);

    using var detail = new SolidBrush(Detail);
    g.FillEllipse(detail, 143 - 16, 268 - 16, 32, 32);                // optical sensor
    g.FillEllipse(detail, 388 - 5, 352 - 5, 10, 10);                  // mic pinhole

    // grille slot on top of the head, following its curve
    var gs = g.Save();
    g.TranslateTransform(322, 150);
    g.RotateTransform(38);
    using (var slot = Rounded(new RectangleF(-30, -12, 60, 24), 12))
    {
        g.FillPath(detail, slot);
        g.DrawPath(new Pen(Ink, line * 0.7f), slot);
    }
    g.Restore(gs);

    g.DrawPath(ink, body);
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

static void Hq(Graphics g)
{
    g.SmoothingMode = SmoothingMode.AntiAlias;
    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
    g.CompositingQuality = CompositingQuality.HighQuality;
}

static void Save(Bitmap b, string path)
{
    b.Save(path, ImageFormat.Png);
    b.Dispose();
}
