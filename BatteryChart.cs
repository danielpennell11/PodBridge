using System.Drawing.Drawing2D;

namespace PodBridge;

/// <summary>
/// Battery history card for one pair (Settings › Devices): left, right and case levels over the
/// last 24 hours or 7 days, with a hover readout and a listening-time summary underneath.
/// </summary>
internal sealed class BatteryChart : Control
{
    readonly BatteryHistory? _history;
    readonly SegmentedControl _range;
    bool _week;
    int? _hoverX;

    int S(int v) => LogicalToDeviceUnits(v);

    // Validated for colour-blind separation and contrast on the card (light and dark steps).
    static Color LeftColor => Theme.Current.Dark ? Color.FromArgb(0x0A, 0x84, 0xFF) : Color.FromArgb(0x00, 0x7A, 0xFF);
    static Color RightColor => Theme.Current.Dark ? Color.FromArgb(0xD0, 0x74, 0x00) : Color.FromArgb(0xC4, 0x6A, 0x00);
    static Color CaseColor => Theme.Current.SubText;

    public BatteryChart(BatteryHistory? history)
    {
        _history = history;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        _range = new SegmentedControl(new[] { "24 Hours", "7 Days" }, "24 Hours");
        _range.SelectedChanged += v => { _week = v == "7 Days"; Invalidate(); };
        Controls.Add(_range);
    }

    public int PreferredHeight => S(276);

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        _range.Bounds = new Rectangle(Width - S(16) - S(170), S(12), S(170), S(26));
        _range.BackColor = Theme.Current.Card;
    }

    TimeSpan Span => _week ? TimeSpan.FromDays(7) : TimeSpan.FromHours(24);

    Rectangle Plot => new(S(18), S(56), Width - S(18) - S(56), S(128));

    List<BatterySample> Visible(DateTime start) =>
        _history?.Samples.Where(s => s.Time >= start - BatteryHistory.MaxGap).ToList() ?? new();

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int? x = Plot.Contains(e.Location) || (e.X >= Plot.Left && e.X <= Plot.Right && e.Y > S(44) && e.Y < Plot.Bottom + S(20)) ? e.X : null;
        if (x != _hoverX) { _hoverX = x; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e) { _hoverX = null; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var t = Theme.Current;
        var g = e.Graphics;
        g.Clear(t.Grouped);
        Draw.Smooth(g);
        Draw.FillRounded(g, t.Card, new RectangleF(0, 0, Width - 0.5f, Height - 0.5f), S(10));
        if (_hoverX == null)
            Draw.Text(g, "Battery", Theme.BodyStrong(10f), new Rectangle(S(18), S(12), S(200), S(26)), t.Text);

        var now = DateTime.Now;
        var start = now - Span;
        var plot = Plot;
        var data = Visible(start);

        float X(DateTime time) => plot.Left + (float)((time - start).TotalMilliseconds / Span.TotalMilliseconds) * plot.Width;
        float Y(int pct) => plot.Bottom - pct / 100f * plot.Height;

        // recessive grid: 0, 50 and 100% with labels on the right
        using (var grid = new Pen(t.Divider, 1f))
        {
            foreach (int pct in new[] { 0, 50, 100 })
            {
                float y = Y(pct);
                if (pct > 0) grid.DashPattern = new[] { 2f, 3f }; else grid.DashStyle = DashStyle.Solid;
                g.DrawLine(grid, plot.Left, y, plot.Right, y);
                Draw.Text(g, $"{pct}%", Theme.Body(8.25f), new Rectangle(plot.Right + S(8), (int)y - S(9), S(44), S(18)), t.SubText);
            }
        }
        // time labels: every 6 hours, or each day
        var tickFont = Theme.Body(8.25f);
        if (_week)
        {
            for (var day = start.Date.AddDays(1); day <= now; day = day.AddDays(1))
            {
                float x = X(day);
                Draw.Text(g, day.ToString("ddd"), tickFont, new Rectangle((int)x + S(3), plot.Bottom + S(4), S(40), S(18)), t.SubText);
                using var tick = new Pen(t.Divider);
                g.DrawLine(tick, x, plot.Top, x, plot.Bottom);
            }
        }
        else
        {
            var first = start.Date.AddHours((start.Hour / 6 + 1) * 6);
            for (var h = first; h <= now; h = h.AddHours(6))
            {
                float x = X(h);
                string label = h.ToString(h.Hour == 0 ? "ddd" : "h tt").ToUpperInvariant();
                Draw.Centered(g, label, tickFont, new Rectangle((int)x - S(30), plot.Bottom + S(4), S(60), S(18)), t.SubText);
                using var tick = new Pen(t.Divider);
                g.DrawLine(tick, x, plot.Bottom, x, plot.Bottom + S(3));
            }
        }

        if (data.Count == 0)
        {
            Draw.Centered(g, "No readings yet. PodBridge records the battery while your AirPods are nearby.",
                Theme.Body(9f), new Rectangle(plot.Left, plot.Top + plot.Height / 2 - S(24), plot.Width, S(22)), t.SubText);
        }
        else
        {
            var clip = g.Clip;
            g.SetClip(new RectangleF(plot.Left, plot.Top - S(3), plot.Width + 1, plot.Height + S(6)));
            Series(g, data, s => s.Case, CaseColor, S(1) * 1.5f, X, Y, now);
            Series(g, data, s => s.Right, RightColor, S(2), X, Y, now);
            Series(g, data, s => s.Left, LeftColor, S(2), X, Y, now);
            g.Clip = clip;
        }

        // legend, always present (names, not colour alone)
        int lx = S(18), ly = plot.Bottom + S(30);
        foreach (var (name, color) in new[] { ("Left", LeftColor), ("Right", RightColor), ("Case", CaseColor) })
        {
            Draw.FillRounded(g, color, new RectangleF(lx, ly + S(5), S(14), S(4)), S(2));
            var size = TextRenderer.MeasureText(g, name, Theme.Body(8.75f), Size.Empty, TextFormatFlags.NoPadding);
            Draw.Text(g, name, Theme.Body(8.75f), new Rectangle(lx + S(19), ly - S(1), size.Width + S(4), S(16)), t.SubText);
            lx += S(19) + size.Width + S(18);
        }

        string summary = _history != null && BatteryHistory.Summary(_history.Samples) is string s ? s
            : "After a few hours of listening, this shows how long each AirPod lasts per charge.";
        Draw.Text(g, summary, Theme.Body(8.75f), new Rectangle(S(18), ly + S(22), Width - S(36), S(44)), t.SubText,
            TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak);

        if (_hoverX is int hx && data.Count > 0) Readout(g, data, hx, start, plot);
    }

    /// <summary>Stepped line (levels change in 10% steps), broken where the AirPods weren't around.</summary>
    static void Series(Graphics g, List<BatterySample> data, Func<BatterySample, int?> level, Color color, float width,
                       Func<DateTime, float> X, Func<int, float> Y, DateTime now)
    {
        using var pen = new Pen(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        var run = new List<PointF>();
        void Flush()
        {
            if (run.Count == 1) { using var b = new SolidBrush(color); g.FillEllipse(b, run[0].X - width, run[0].Y - width, width * 2, width * 2); }
            else if (run.Count > 1) g.DrawLines(pen, run.ToArray());
            run.Clear();
        }
        for (int i = 0; i < data.Count; i++)
        {
            if (level(data[i]) is not int v) { Flush(); continue; }
            float x = X(data[i].Time), y = Y(v);
            if (run.Count > 0)
            {
                bool joined = data[i].Time - data[i - 1].Time <= BatteryHistory.MaxGap;
                if (!joined) Flush();
                else run.Add(new PointF(x, run[^1].Y));   // hold the previous level until this reading
            }
            run.Add(new PointF(x, y));
            // the newest reading holds its level until now (or for a short while if it's older)
            bool last = i == data.Count - 1 || level(data[i + 1]) == null || data[i + 1].Time - data[i].Time > BatteryHistory.MaxGap;
            if (last)
            {
                var until = data[i].Time + TimeSpan.FromMinutes(10);
                if (now - data[i].Time < BatteryHistory.MaxGap) until = now;
                run.Add(new PointF(X(until), y));
            }
        }
        Flush();
    }

    /// <summary>Crosshair with the levels at the time under the mouse.</summary>
    void Readout(Graphics g, List<BatterySample> data, int hx, DateTime start, Rectangle plot)
    {
        var t = Theme.Current;
        var time = start + TimeSpan.FromMilliseconds((hx - plot.Left) / (double)plot.Width * Span.TotalMilliseconds);
        var at = data.LastOrDefault(s => s.Time <= time);
        using (var pen = new Pen(Color.FromArgb(140, t.SubText), 1f))
            g.DrawLine(pen, hx, plot.Top, hx, plot.Bottom);

        string when = time.ToString(_week ? "ddd h:mm tt" : "h:mm tt");
        string text = at == null || time - at.Time > BatteryHistory.MaxGap
            ? $"{when}  ·  not nearby"
            : $"{when}  ·  L {Pct(at.Left, at.LeftCharging)}   R {Pct(at.Right, at.RightCharging)}   Case {Pct(at.Case, at.CaseCharging)}";
        // shown in the header, where the title sits, so it never covers the lines
        Draw.Text(g, text, Theme.BodyStrong(9f), new Rectangle(S(18), S(12), _range.Left - S(26), S(26)), t.Text);
    }

    static string Pct(int? v, bool charging) => v is int p ? $"{p}%{(charging ? "⚡" : "")}" : "—";
}
