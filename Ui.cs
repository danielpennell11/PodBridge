using System.Drawing.Drawing2D;

namespace PodBridge;

/// <summary>Drawing helpers shared by every window.</summary>
internal static class Draw
{
    public static GraphicsPath Rounded(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        if (r.Width <= 0 || r.Height <= 0) return p;
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0.5f) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static void FillRounded(Graphics g, Color c, RectangleF r, float radius)
    {
        using var path = Rounded(r, radius);
        using var b = new SolidBrush(c);
        g.FillPath(b, path);
    }

    public static Color Mix(Color a, Color b, float k) => Color.FromArgb(
        (int)(a.A + (b.A - a.A) * k), (int)(a.R + (b.R - a.R) * k), (int)(a.G + (b.G - a.G) * k), (int)(a.B + (b.B - a.B) * k));

    public static void Smooth(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
    }

    public static void Text(Graphics g, string text, Font font, Rectangle r, Color c,
                            TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter)
    {
        flags |= TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
        if (GlassCanvas.Is(g)) GlassCanvas.Text(g, text, font, r, c, flags);
        else TextRenderer.DrawText(g, text, font, r, c, flags);
    }

    public static void Centered(Graphics g, string text, Font font, Rectangle r, Color c) =>
        Text(g, text, font, r, c, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

    /// <summary>Horizontal battery icon, Apple-style: monochrome fill, green when charging, red when low.</summary>
    public static void Battery(Graphics g, RectangleF r, int? pct, bool charging, Theme t)
    {
        Smooth(g);
        float nubW = Math.Max(1.5f, r.Height * 0.12f);
        var body = new RectangleF(r.X, r.Y, r.Width - nubW - 1, r.Height);
        float radius = r.Height * 0.3f;
        float stroke = Math.Max(1f, r.Height / 11f);
        var outlineColor = Color.FromArgb(t.Dark ? 120 : 110, t.Text);
        using (var path = Rounded(body, radius))
        using (var pen = new Pen(outlineColor, stroke))
            g.DrawPath(pen, path);
        var nub = new RectangleF(body.Right + 1, r.Y + r.Height * 0.32f, nubW, r.Height * 0.36f);
        FillRounded(g, outlineColor, nub, nubW / 2);

        if (pct is int p)
        {
            float inset = stroke + Math.Max(1f, r.Height / 9f);
            var inner = RectangleF.Inflate(body, -inset, -inset);
            float w = Math.Max(inner.Height * 0.5f, inner.Width * Math.Clamp(p, 0, 100) / 100f);
            var fill = charging ? t.Green : p <= 20 ? t.Red : t.Text;
            FillRounded(g, fill, new RectangleF(inner.X, inner.Y, w, inner.Height), radius * 0.6f);
        }
        if (charging) Bolt(g, body, t.Dark ? Color.Black : Color.White, outlineColor);
    }

    /// <summary>Lightning bolt glyph centered in a rectangle.</summary>
    public static void Bolt(Graphics g, RectangleF r, Color fill, Color edge)
    {
        float h = r.Height * 0.86f, w = h * 0.55f;
        float x = r.X + (r.Width - w) / 2, y = r.Y + (r.Height - h) / 2;
        var pts = new[]
        {
            new PointF(x + w * 0.62f, y),
            new PointF(x + w * 0.05f, y + h * 0.58f),
            new PointF(x + w * 0.45f, y + h * 0.58f),
            new PointF(x + w * 0.36f, y + h),
            new PointF(x + w * 0.95f, y + h * 0.40f),
            new PointF(x + w * 0.55f, y + h * 0.40f),
        };
        using var b = new SolidBrush(fill);
        using var p = new Pen(edge, Math.Max(0.8f, h / 14f)) { LineJoin = LineJoin.Round };
        g.FillPolygon(b, pts);
        g.DrawPolygon(p, pts);
    }

    /// <summary>One battery column: glyph + percentage, label underneath.</summary>
    public static void BatteryColumn(Graphics g, Rectangle r, string label, int? pct, bool charging, Theme t, int glyphH)
    {
        int glyphW = (int)(glyphH * 2.1f);
        string value = pct is int p ? $"{p}%" : "—";
        var valueFont = Theme.BodyStrong(9.75f);
        var valueSize = TextRenderer.MeasureText(value, valueFont, Size.Empty, TextFormatFlags.NoPadding);
        int gap = Math.Max(4, glyphH / 3);
        int total = glyphW + gap + valueSize.Width;
        int x = r.X + (r.Width - total) / 2;
        int top = r.Y;
        Battery(g, new RectangleF(x, top + (valueSize.Height - glyphH) / 2f, glyphW, glyphH), pct, charging, t);
        Text(g, value, valueFont, new Rectangle(x + glyphW + gap, top, valueSize.Width + 2, valueSize.Height), pct is null ? t.SubText : t.Text);
        Centered(g, label, Theme.Body(8.25f), new Rectangle(r.X, top + valueSize.Height + 2, r.Width, r.Height - valueSize.Height - 2), t.SubText);
    }
}

internal enum Pose { Buds, OpenCase, ClosedCase }

/// <summary>Generic earbud and case illustrations, used until you add your own images.</summary>
internal static class Art
{
    public static void Buds(Graphics g, RectangleF r, Theme t)
    {
        Draw.Smooth(g);
        float s = Math.Min(r.Width, r.Height);
        float ox = r.X + (r.Width - s) / 2, oy = r.Y + (r.Height - s) / 2;
        Bud(g, ox + s * 0.14f, oy + s * 0.10f, s * 0.34f, mirrored: false, t);
        Bud(g, ox + s * 0.52f, oy + s * 0.10f, s * 0.34f, mirrored: true, t);
    }

    static void Bud(Graphics g, float x, float y, float w, bool mirrored, Theme t)
    {
        float head = w * 0.92f;
        var headRect = new RectangleF(x, y, head, head * 0.86f);
        float stemW = w * 0.30f, stemH = w * 1.55f;
        float stemX = mirrored ? x + head * 0.08f : x + head - stemW - head * 0.08f;
        var stem = new RectangleF(stemX, y + head * 0.55f, stemW, stemH);

        using var path = new GraphicsPath { FillMode = FillMode.Winding };
        path.AddEllipse(headRect);
        using (var stemPath = Draw.Rounded(stem, stemW / 2)) path.AddPath(stemPath, false);
        var bounds = path.GetBounds();
        var top = t.Dark ? Color.FromArgb(250, 250, 252) : Color.White;
        var bottom = t.Dark ? Color.FromArgb(200, 200, 206) : Color.FromArgb(226, 226, 232);
        using (var brush = new LinearGradientBrush(bounds, top, bottom, LinearGradientMode.Vertical))
            g.FillPath(brush, path);
        using (var pen = new Pen(Color.FromArgb(t.Dark ? 60 : 40, 0, 0, 0), Math.Max(1f, w / 40f)))
            g.DrawPath(pen, path);

        // Speaker mesh hint.
        float m = head * 0.26f;
        var mesh = new RectangleF(mirrored ? headRect.Right - m * 1.5f : headRect.X + m * 0.5f, headRect.Y + head * 0.28f, m, m * 0.7f);
        using var meshBrush = new SolidBrush(Color.FromArgb(70, 40, 40, 46));
        g.FillEllipse(meshBrush, mesh);
    }

    public static void Case(Graphics g, RectangleF r, Theme t)
    {
        Draw.Smooth(g);
        float s = Math.Min(r.Width, r.Height);
        float w = s * 0.82f, h = w * 0.74f;
        var body = new RectangleF(r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h);
        var top = t.Dark ? Color.FromArgb(250, 250, 252) : Color.White;
        var bottom = t.Dark ? Color.FromArgb(196, 196, 202) : Color.FromArgb(222, 222, 228);
        using (var path = Draw.Rounded(body, h * 0.34f))
        {
            using (var brush = new LinearGradientBrush(body, top, bottom, LinearGradientMode.Vertical))
                g.FillPath(brush, path);
            using var pen = new Pen(Color.FromArgb(t.Dark ? 60 : 40, 0, 0, 0), Math.Max(1f, w / 90f));
            g.DrawPath(pen, path);
        }
        using (var lid = new Pen(Color.FromArgb(60, 0, 0, 0), Math.Max(1f, w / 120f)))
            g.DrawLine(lid, body.X + w * 0.04f, body.Y + h * 0.30f, body.Right - w * 0.04f, body.Y + h * 0.30f);
        using var led = new SolidBrush(t.Green);
        float d = w * 0.03f;
        g.FillEllipse(led, body.X + (w - d) / 2, body.Y + h * 0.55f, d, d);
    }

    /// <summary>Open case with the buds visible inside.</summary>
    public static void OpenCase(Graphics g, RectangleF r, Theme t)
    {
        Draw.Smooth(g);
        float s = Math.Min(r.Width, r.Height);
        float w = s * 0.74f, h = w * 0.62f;
        float x = r.X + (r.Width - w) / 2, y = r.Y + r.Height - h - s * 0.06f;
        var top = t.Dark ? Color.FromArgb(250, 250, 252) : Color.White;
        var bottom = t.Dark ? Color.FromArgb(196, 196, 202) : Color.FromArgb(222, 222, 228);
        using var edge = new Pen(Color.FromArgb(t.Dark ? 60 : 40, 0, 0, 0), Math.Max(1f, w / 90f));

        // Lid, tipped back behind the body.
        var lid = new RectangleF(x + w * 0.02f, y - h * 0.78f, w * 0.96f, h * 0.62f);
        using (var lidPath = Draw.Rounded(lid, lid.Height * 0.45f))
        using (var lidBrush = new LinearGradientBrush(lid, bottom, top, LinearGradientMode.Vertical))
        {
            g.FillPath(lidBrush, lidPath);
            g.DrawPath(edge, lidPath);
        }
        var lidInner = RectangleF.Inflate(lid, -w * 0.06f, -h * 0.08f);
        Draw.FillRounded(g, Color.FromArgb(t.Dark ? 70 : 40, 60, 60, 70), lidInner, lidInner.Height * 0.4f);

        // Body.
        var body = new RectangleF(x, y - h * 0.08f, w, h);
        using (var bodyPath = Draw.Rounded(body, h * 0.36f))
        using (var bodyBrush = new LinearGradientBrush(body, top, bottom, LinearGradientMode.Vertical))
        {
            g.FillPath(bodyBrush, bodyPath);
            g.DrawPath(edge, bodyPath);
        }
        // Cavity with two bud tops.
        var cavity = new RectangleF(body.X + w * 0.12f, body.Y + h * 0.06f, w * 0.76f, h * 0.30f);
        Draw.FillRounded(g, Color.FromArgb(t.Dark ? 90 : 55, 40, 40, 48), cavity, cavity.Height / 2);
        float d = cavity.Height * 1.05f;
        using var budBrush = new SolidBrush(top);
        g.FillEllipse(budBrush, cavity.X + cavity.Width * 0.22f - d / 2, cavity.Y - d * 0.35f, d, d);
        g.FillEllipse(budBrush, cavity.X + cavity.Width * 0.78f - d / 2, cavity.Y - d * 0.35f, d, d);
        g.DrawEllipse(edge, cavity.X + cavity.Width * 0.22f - d / 2, cavity.Y - d * 0.35f, d, d);
        g.DrawEllipse(edge, cavity.X + cavity.Width * 0.78f - d / 2, cavity.Y - d * 0.35f, d, d);
        using var led = new SolidBrush(t.Green);
        float ld = w * 0.03f;
        g.FillEllipse(led, body.X + (w - ld) / 2, body.Y + h * 0.58f, ld, ld);
    }

    /// <summary>Shows the user's image if there is one, otherwise the generic art for that pose.</summary>
    public static void Device(Graphics g, Image? img, RectangleF r, Theme t, Pose fallback)
    {
        if (img == null)
        {
            switch (fallback)
            {
                case Pose.OpenCase: OpenCase(g, r, t); break;
                case Pose.ClosedCase: Case(g, r, t); break;
                default: Buds(g, r, t); break;
            }
            return;
        }
        Draw.Smooth(g);
        try
        {
            double s = Math.Min(r.Width / img.Width, r.Height / img.Height);
            float w = (float)(img.Width * s), h = (float)(img.Height * s);
            g.DrawImage(img, r.X + (r.Width - w) / 2, r.Y + (r.Height - h) / 2, w, h);
        }
        catch (ArgumentException)
        {
            // The image was replaced in Settings while this was on screen.
            Device(g, null, r, t, fallback);
        }
    }
}

/// <summary>Base for custom-painted controls with hover/press tracking.</summary>
internal abstract class PaintedControl : Control
{
    protected bool Hover, Pressed;

    protected PaintedControl()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                 | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        Cursor = Cursors.Hand;
        TabStop = false;
    }

    protected int S(int v) => LogicalToDeviceUnits(v);

    protected override void OnMouseEnter(EventArgs e) { Hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { Hover = false; Pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { Pressed = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { Pressed = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); base.OnEnabledChanged(e); }

    /// <summary>
    /// Frosted-glass parents paint their backdrop behind us; otherwise BackColor is ambient
    /// (follows the parent unless set explicitly).
    /// </summary>
    protected void PaintParentBackground(PaintEventArgs e) => Backdrop.PaintBehind(this, e.Graphics);
}

internal enum PillStyle { Primary, Secondary, Plain, Destructive }

/// <summary>Rounded "pill" button with Apple-style fills.</summary>
internal sealed class PillButton : PaintedControl
{
    PillStyle _style;
    public PillStyle Style { get => _style; set { _style = value; Invalidate(); } }
    public float FontSize { get; set; } = 9.75f;

    public PillButton(string text, PillStyle style = PillStyle.Primary)
    {
        Text = text;
        _style = style;
    }

    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

    /// <summary>Greys the button out with a new label (e.g. "Checking…"), keeping its right edge in place.</summary>
    public void ShowBusy(string text)
    {
        int right = Right;
        Enabled = false;
        Text = text;
        Size = Measure(Height);
        Left = right - Width;
    }

    public Size Measure(int height)
    {
        using var g = CreateGraphics();
        var sz = TextRenderer.MeasureText(g, Text, Theme.BodyStrong(FontSize), Size.Empty, TextFormatFlags.NoPadding);
        return new Size(sz.Width + height, height);
    }

    protected override void OnPaint(PaintEventArgs e) => GlassCanvas.Paint(this, e, Render);

    void Render(Graphics g)
    {
        Backdrop.PaintBehind(this, g);
        var t = Theme.Current;
        Draw.Smooth(g);
        var r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);

        Color back, fore;
        switch (_style)
        {
            case PillStyle.Primary:
                back = Pressed ? t.AccentPressed : Hover ? ControlPaint.Light(t.Accent, 0.08f) : t.Accent;
                fore = Color.White;
                break;
            case PillStyle.Secondary:
                back = Pressed ? t.FillPressed : Hover ? Draw.Mix(t.Fill, t.FillPressed, 0.5f) : t.Fill;
                fore = t.Text;
                break;
            case PillStyle.Destructive:
                back = Pressed ? t.FillPressed : Hover ? t.Fill : Color.Transparent;
                fore = t.Red;
                break;
            default:
                back = Pressed ? t.FillPressed : Hover ? t.Fill : Color.Transparent;
                fore = t.Accent;
                break;
        }
        if (!Enabled)
        {
            // Text is drawn opaque (TextRenderer ignores alpha), so fade by mixing toward the card colour.
            back = _style == PillStyle.Primary ? Draw.Mix(t.Accent, t.Card, 0.45f)
                 : back.A > 0 ? Draw.Mix(back, t.Card, 0.4f) : back;
            fore = _style == PillStyle.Primary ? Draw.Mix(Color.White, back, 0.3f) : Draw.Mix(fore, t.Card, 0.55f);
        }
        if (back.A > 0) Draw.FillRounded(g, back, r, r.Height / 2);
        Draw.Centered(g, Text, Theme.BodyStrong(FontSize), ClientRectangle, fore);
    }
}

internal enum Glyph { Close, Gear, Chevron, Speaker }

/// <summary>Small round icon button (close ×, settings gear).</summary>
internal sealed class IconButton : PaintedControl
{
    public Glyph Glyph { get; set; }

    public IconButton(Glyph glyph) { Glyph = glyph; }

    protected override void OnPaint(PaintEventArgs e) => GlassCanvas.Paint(this, e, Render);

    void Render(Graphics g)
    {
        Backdrop.PaintBehind(this, g);
        var t = Theme.Current;
        Draw.Smooth(g);
        var r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        var back = Pressed ? t.FillPressed : Hover ? t.Fill : Color.FromArgb(t.Dark ? 60 : 0, t.Fill);
        if (Glyph == Glyph.Close) back = Pressed ? t.FillPressed : Hover ? t.FillPressed : t.Fill;
        if (back.A > 0)
        {
            using var bb = new SolidBrush(back);
            g.FillEllipse(bb, r);
        }

        float s = Math.Min(Width, Height);
        using var pen = new Pen(t.SubText, Math.Max(1.4f, s / 14f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        float cx = Width / 2f, cy = Height / 2f;
        switch (Glyph)
        {
            case Glyph.Close:
            {
                float k = s * 0.17f;
                g.DrawLine(pen, cx - k, cy - k, cx + k, cy + k);
                g.DrawLine(pen, cx + k, cy - k, cx - k, cy + k);
                break;
            }
            case Glyph.Gear:
            {
                float ro = s * 0.30f, ri = s * 0.13f;
                for (int i = 0; i < 8; i++)
                {
                    double a = i * Math.PI / 4;
                    g.DrawLine(pen, cx + (float)Math.Cos(a) * ro * 0.72f, cy + (float)Math.Sin(a) * ro * 0.72f,
                                    cx + (float)Math.Cos(a) * ro, cy + (float)Math.Sin(a) * ro);
                }
                g.DrawEllipse(pen, cx - ro * 0.72f, cy - ro * 0.72f, ro * 1.44f, ro * 1.44f);
                g.DrawEllipse(pen, cx - ri, cy - ri, ri * 2, ri * 2);
                break;
            }
            case Glyph.Speaker:
            {
                float u = s * 0.075f;
                float x0 = cx - u * 4.2f;
                using var fill = new SolidBrush(t.SubText);
                // Speaker body + cone.
                var body = new PointF[]
                {
                    new(x0, cy - u * 1.3f), new(x0 + u * 1.8f, cy - u * 1.3f), new(x0 + u * 4f, cy - u * 3.2f),
                    new(x0 + u * 4f, cy + u * 3.2f), new(x0 + u * 1.8f, cy + u * 1.3f), new(x0, cy + u * 1.3f),
                };
                g.FillPolygon(fill, body);
                // Sound waves.
                float ax = x0 + u * 3.2f;
                g.DrawArc(pen, ax, cy - u * 2.4f, u * 4.2f, u * 4.8f, -45, 90);
                g.DrawArc(pen, ax - u * 0.6f, cy - u * 4.2f, u * 7f, u * 8.4f, -45, 90);
                break;
            }
            case Glyph.Chevron:
            {
                float k = s * 0.14f;
                g.DrawLines(pen, new[] { new PointF(cx - k * 0.5f, cy - k), new PointF(cx + k * 0.5f, cy), new PointF(cx - k * 0.5f, cy + k) });
                break;
            }
        }
    }
}

/// <summary>iOS-style switch with an animated knob.</summary>
internal sealed class ToggleSwitch : PaintedControl
{
    bool _checked;
    float _pos; // 0 = off, 1 = on
    readonly System.Windows.Forms.Timer _anim = new() { Interval = 12 };

    public event EventHandler? CheckedChanged;

    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value) return;
            _checked = value;
            _anim.Start();
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public ToggleSwitch(bool initial)
    {
        _checked = initial;
        _pos = initial ? 1 : 0;
        _anim.Tick += (_, _) =>
        {
            float target = _checked ? 1 : 0;
            _pos += (target - _pos) * 0.35f;
            if (Math.Abs(target - _pos) < 0.02f) { _pos = target; _anim.Stop(); }
            Invalidate();
        };
    }

    protected override void OnClick(EventArgs e)
    {
        if (Enabled) Checked = !Checked;
        base.OnClick(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        PaintParentBackground(e);
        var t = Theme.Current;
        var g = e.Graphics;
        Draw.Smooth(g);
        var r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        var off = t.Dark ? Color.FromArgb(72, 72, 74) : Color.FromArgb(220, 220, 225);
        var on = t.Green;
        var track = Blend(off, on, _pos);
        if (!Enabled) track = Color.FromArgb(120, track);
        Draw.FillRounded(g, track, r, r.Height / 2);

        float pad = Height * 0.08f;
        float d = Height - pad * 2;
        float x = r.X + pad + (r.Width - pad * 2 - d) * _pos;
        var knob = new RectangleF(x, r.Y + pad, d, d);
        using (var shadow = new SolidBrush(Color.FromArgb(40, 0, 0, 0)))
            g.FillEllipse(shadow, RectangleF.Inflate(new RectangleF(knob.X, knob.Y + 1, knob.Width, knob.Height), 0.5f, 0.5f));
        using var knobBrush = new SolidBrush(Color.White);
        g.FillEllipse(knobBrush, knob);
    }

    static Color Blend(Color a, Color b, float k) => Color.FromArgb(
        (int)(a.A + (b.A - a.A) * k), (int)(a.R + (b.R - a.R) * k), (int)(a.G + (b.G - a.G) * k), (int)(a.B + (b.B - a.B) * k));

    protected override void Dispose(bool disposing)
    {
        if (disposing) _anim.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>Thin Apple-style slider.</summary>
internal sealed class Slider : PaintedControl
{
    int _value;
    bool _dragging;
    public int Minimum { get; init; }
    public int Maximum { get; init; } = 100;
    public event EventHandler? ValueChanged;

    public int Value
    {
        get => _value;
        set
        {
            int v = Math.Clamp(value, Minimum, Maximum);
            if (v == _value) return;
            _value = v;
            Invalidate();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public Slider(int min, int max, int value)
    {
        Minimum = min;
        Maximum = max;
        _value = Math.Clamp(value, min, max);
    }

    float Knob => Height * 0.62f;

    void SetFromMouse(int x)
    {
        float left = Knob / 2, right = Width - Knob / 2;
        float k = Math.Clamp((x - left) / Math.Max(1, right - left), 0, 1);
        Value = (int)Math.Round(Minimum + k * (Maximum - Minimum));
    }

    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { _dragging = true; SetFromMouse(e.X); } }
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (_dragging) SetFromMouse(e.X); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _dragging = false; }

    protected override void OnPaint(PaintEventArgs e)
    {
        PaintParentBackground(e);
        var t = Theme.Current;
        var g = e.Graphics;
        Draw.Smooth(g);
        float knob = Knob;
        float left = knob / 2, right = Width - knob / 2;
        float k = Maximum == Minimum ? 0 : (float)(_value - Minimum) / (Maximum - Minimum);
        float x = left + (right - left) * k;
        float th = Math.Max(3f, Height * 0.14f);
        float cy = Height / 2f;
        Draw.FillRounded(g, t.Dark ? Color.FromArgb(72, 72, 74) : Color.FromArgb(220, 220, 225), new RectangleF(left, cy - th / 2, right - left, th), th / 2);
        Draw.FillRounded(g, t.Accent, new RectangleF(left, cy - th / 2, x - left, th), th / 2);
        var kr = new RectangleF(x - knob / 2, cy - knob / 2, knob, knob);
        using (var shadow = new SolidBrush(Color.FromArgb(45, 0, 0, 0)))
            g.FillEllipse(shadow, new RectangleF(kr.X, kr.Y + 1.2f, kr.Width, kr.Height));
        using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, kr);
        using (var p = new Pen(Color.FromArgb(30, 0, 0, 0))) g.DrawEllipse(p, kr);
    }
}

/// <summary>Simple easing animation driver.</summary>
internal sealed class Tween : IDisposable
{
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 10 };
    readonly System.Diagnostics.Stopwatch _clock = new();
    double _from, _to, _ms;
    Action<double>? _apply;
    Action? _done;

    public Tween() => _timer.Tick += (_, _) => Step();

    public bool Running => _timer.Enabled;

    public void Run(double from, double to, double ms, Action<double> apply, Action? done = null)
    {
        _from = from; _to = to; _ms = Math.Max(1, ms); _apply = apply; _done = done;
        _clock.Restart();
        _timer.Start();
        Step();
    }

    void Step()
    {
        double k = Math.Min(1, _clock.Elapsed.TotalMilliseconds / _ms);
        double eased = 1 - Math.Pow(1 - k, 3); // ease-out cubic
        _apply?.Invoke(_from + (_to - _from) * eased);
        if (k >= 1)
        {
            _timer.Stop();
            var d = _done;
            _done = null;
            d?.Invoke();
        }
    }

    public void Stop() => _timer.Stop();
    public void Dispose() => _timer.Dispose();
}

/// <summary>Themed context menu: rounded accent highlight, no gray image margin.</summary>
internal sealed class MenuRenderer : ToolStripProfessionalRenderer
{
    public MenuRenderer() { RoundedEdges = true; }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) => e.Graphics.Clear(Theme.Current.Window);

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var p = new Pen(Theme.Current.Divider);
        e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled) return;
        Draw.Smooth(e.Graphics);
        Draw.FillRounded(e.Graphics, Theme.Current.Accent, new RectangleF(4, 1, e.Item.Width - 8, e.Item.Height - 2), 5);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        var t = Theme.Current;
        bool shortcut = e.Item is ToolStripMenuItem mi && e.Text == mi.ShortcutKeyDisplayString;
        e.TextColor = !e.Item.Enabled ? t.Tertiary
            : e.Item.Selected ? Color.White
            : shortcut ? t.SubText : t.Text;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var g = e.Graphics;
        Draw.Smooth(g);
        var r = e.ImageRectangle;
        var color = e.Item.Selected ? Color.White : Theme.Current.Accent;
        using var pen = new Pen(color, Math.Max(1.6f, r.Height / 9f)) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
        g.DrawLines(pen, new[]
        {
            new PointF(r.X + r.Width * 0.22f, r.Y + r.Height * 0.52f),
            new PointF(r.X + r.Width * 0.42f, r.Y + r.Height * 0.72f),
            new PointF(r.X + r.Width * 0.80f, r.Y + r.Height * 0.30f),
        });
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        int y = e.Item.Height / 2;
        using var p = new Pen(Theme.Current.Divider);
        e.Graphics.DrawLine(p, 10, y, e.Item.Width - 10, y);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = e.Item != null && e.Item.Selected ? Color.White : Theme.Current.SubText;
        base.OnRenderArrow(e);
    }
}

/// <summary>Small themed tooltip (owner-drawn so it matches light/dark).</summary>
internal sealed class ThemedToolTip : ToolTip
{
    public ThemedToolTip()
    {
        OwnerDraw = true;
        InitialDelay = 450;
        ReshowDelay = 100;
        AutoPopDelay = 5000;
        Popup += (_, e) =>
        {
            var size = TextRenderer.MeasureText(GetToolTip(e.AssociatedControl), Theme.Body(9f));
            e.ToolTipSize = new Size(size.Width + 16, size.Height + 10);
        };
        Draw += (_, e) =>
        {
            var t = Theme.Current;
            e.Graphics.Clear(t.Card);
            using (var pen = new Pen(t.Divider))
                e.Graphics.DrawRectangle(pen, 0, 0, e.Bounds.Width - 1, e.Bounds.Height - 1);
            TextRenderer.DrawText(e.Graphics, e.ToolTipText, Theme.Body(9f), e.Bounds, t.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        };
    }
}
