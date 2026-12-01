namespace PodBridge;

/// <summary>Measures your AirPods' signal at your desk and sets the "nearby" threshold from it.</summary>
internal sealed class CalibrationForm : Form
{
    const int Seconds = 15;
    const int MarginDb = 10;

    readonly PillButton _start = new("Start", PillStyle.Primary);
    readonly PillButton _save = new("Use This Setting", PillStyle.Primary);
    readonly PillButton _close = new("Cancel", PillStyle.Secondary);
    readonly System.Windows.Forms.Timer _timer = new() { Interval = 100 };
    readonly List<int> _samples = new();
    readonly int _current;
    DateTime _until;
    bool _running;
    double _progress;
    int? _median, _threshold;
    string _status = "";

    /// <summary>(median dBm at desk, new popup threshold)</summary>
    public event Action<int, int>? Saved;

    int S(int v) => LogicalToDeviceUnits(v);

    public CalibrationForm(int currentThreshold)
    {
        _current = currentThreshold;
        AutoScaleMode = AutoScaleMode.None;
        Text = "Calibrate Nearby Detection";
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        DoubleBuffered = true;
        ClientSize = new Size(S(460), S(330));
        BackColor = Theme.Current.Window;
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!); } catch { }

        _save.Visible = false;
        Controls.AddRange(new Control[] { _start, _save, _close });
        LayoutButtons();

        _start.Click += (_, _) => StartRun();
        _save.Click += (_, _) =>
        {
            if (_median is int m && _threshold is int t) { Saved?.Invoke(m, t); Close(); }
        };
        _close.Click += (_, _) => Close();
        _timer.Tick += (_, _) => Tick();
        _status = $"Current setting: {_current} dBm";
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Native.DarkTitleBar(Handle, Theme.Current.Dark);
    }

    void LayoutButtons()
    {
        int h = S(34), y = ClientSize.Height - h - S(20), w = S(150);
        _close.Bounds = new Rectangle(S(24), y, S(110), h);
        _start.Bounds = new Rectangle(ClientSize.Width - w - S(24), y, w, h);
        _save.Bounds = _start.Bounds;
    }

    void StartRun()
    {
        _samples.Clear();
        _median = _threshold = null;
        _save.Visible = false;
        _start.Visible = true;
        _start.Enabled = false;
        _start.Text = "Measuring…";
        _until = DateTime.Now.AddSeconds(Seconds);
        _running = true;
        _timer.Start();
    }

    /// <summary>Called by the app for each broadcast from one of your registered pairs.</summary>
    public void OnSighting(Sighting s)
    {
        if (_running) _samples.Add(s.Rssi);
    }

    void Tick()
    {
        double left = (_until - DateTime.Now).TotalSeconds;
        _progress = Math.Clamp(1 - left / Seconds, 0, 1);
        _status = _samples.Count == 0 ? "Listening…" : $"{_samples.Count} readings · latest {_samples[^1]} dBm";
        Invalidate();
        if (left > 0) return;

        _timer.Stop();
        _running = false;
        _start.Enabled = true;
        _start.Text = "Try Again";
        if (_samples.Count < 8)
        {
            _status = $"Only {_samples.Count} readings. Open the case lid (it broadcasts most then) and try again.";
            Invalidate();
            return;
        }
        var sorted = _samples.OrderBy(x => x).ToList();
        _median = sorted[sorted.Count / 2];
        _threshold = Math.Clamp(_median.Value - MarginDb, -95, -35);
        _status = $"Desk signal {_median} dBm (range {sorted[0]} to {sorted[^1]}). New setting: {_threshold} dBm.";
        _start.Visible = false;
        _save.Visible = true;
        _close.Text = "Cancel";
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var t = Theme.Current;
        g.Clear(t.Window);
        Draw.Smooth(g);
        int w = ClientSize.Width;

        Art.Case(g, new RectangleF((w - S(96)) / 2f, S(18), S(96), S(80)), t);
        Draw.Centered(g, "Calibrate at your desk", Theme.Title(14f), new Rectangle(S(24), S(104), w - S(48), S(28)), t.Text);
        Draw.Text(g, "Sit where you usually work and hold the open case of your AirPods about where they'd be when you wear them. " +
                     $"Click Start and keep still for {Seconds} seconds.",
            Theme.Body(9.5f), new Rectangle(S(36), S(136), w - S(72), S(56)), t.SubText,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.WordBreak);

        var track = new RectangleF(S(36), S(204), w - S(72), S(6));
        Draw.FillRounded(g, t.Fill, track, track.Height / 2);
        if (_progress > 0)
            Draw.FillRounded(g, t.Accent, new RectangleF(track.X, track.Y, Math.Max(track.Height, track.Width * (float)_progress), track.Height), track.Height / 2);

        Draw.Text(g, _status, Theme.Body(9f), new Rectangle(S(36), S(218), w - S(72), S(40)), t.SubText,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.WordBreak);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }
}
