namespace PodBridge;

/// <summary>What the popup card should show.</summary>
internal sealed record PopupContent(
    string Title,
    string Subtitle,
    ProximityMessage? Battery,
    string? Primary,
    int AutoCloseMs,
    Image? Still,
    Pose Fallback,
    IReadOnlyList<Image>? Frames = null,
    bool Animate = false,
    int Fps = 30,
    bool Warning = false);

/// <summary>
/// iOS-style card in the bottom-right corner: device image, battery, one clear action.
/// Never takes focus, so it won't interrupt the app you're working in.
/// </summary>
internal sealed class PopupForm : Form, IBackdropHost
{
    readonly IconButton _close = new(Glyph.Close);
    readonly PillButton _primary = new("Connect");
    readonly System.Windows.Forms.Timer _autoClose = new();
    readonly System.Windows.Forms.Timer _frameTimer = new();
    readonly Tween _tween = new();
    readonly Glass _glass = new();
    PopupContent? _c;
    int _frame = -1;
    int _batteryTop, _subtitleTop;
    bool _hiding;
    Point _restLocation;

    public event Action? PrimaryClicked;
    /// <summary>true = the user closed it, false = it timed out.</summary>
    public event Action<bool>? Dismissed;

    public bool IsShowing => Visible && !_hiding;

    int S(int v) => LogicalToDeviceUnits(v);

    public PopupForm()
    {
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        DoubleBuffered = true;
        BackColor = Theme.Current.Window;

        Controls.Add(_close);
        Controls.Add(_primary);
        _primary.Click += (_, _) => PrimaryClicked?.Invoke();
        _close.Click += (_, _) => { Dismiss(); Dismissed?.Invoke(true); };
        _autoClose.Tick += (_, _) => { Dismiss(); Dismissed?.Invoke(false); };
        _frameTimer.Tick += (_, _) =>
        {
            var frames = _c?.Frames;
            if (frames == null || ++_frame >= frames.Count - 1) { _frame = frames == null ? -1 : frames.Count - 1; _frameTimer.Stop(); }
            Invalidate();
        };
    }

    public void Present(PopupContent c)
    {
        bool wasShowing = IsShowing;
        _c = c;
        BackColor = Theme.Current.Window;

        // Image / animation.
        if (c.Animate && c.Frames is { Count: > 0 })
        {
            _frame = 0;
            _frameTimer.Interval = Math.Max(10, 1000 / Math.Clamp(c.Fps, 1, 120));
            _frameTimer.Start();
        }
        else if (!wasShowing)
        {
            _frameTimer.Stop();
            _frame = c.Still == null && c.Frames is { Count: > 0 } ? c.Frames.Count - 1 : -1;
        }

        LayoutCard();
        _autoClose.Stop();
        if (c.AutoCloseMs > 0)
        {
            _autoClose.Interval = c.AutoCloseMs;
            _autoClose.Start();
        }

        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1040);
        _restLocation = new Point(area.Right - Width - S(14), area.Bottom - Height - S(14));

        if (!Visible || _hiding)
        {
            if (!Visible)
            {
                // Snapshot what's behind the card (with room for the slide-in and for the card growing).
                _glass.Capture(new Rectangle(_restLocation.X, _restLocation.Y - S(160), Width, Height + S(160) + S(18)));
            }
            _hiding = false;
            Opacity = 0;
            Location = new Point(_restLocation.X, _restLocation.Y + S(18));
            if (!Visible) Show();
            Native.StylePopup(Handle);
            int startY = Location.Y;
            _tween.Run(0, 1, 260, k =>
            {
                Opacity = k;
                Location = new Point(_restLocation.X, (int)(startY + (_restLocation.Y - startY) * k));
                Invalidate(true); // keep the glass lined up with the screen while sliding
            });
        }
        else
        {
            Location = _restLocation;
            Opacity = 1;
        }
        Invalidate();
    }

    public void Dismiss()
    {
        _autoClose.Stop();
        if (!Visible || _hiding) return;
        _hiding = true;
        double start = Opacity;
        _tween.Run(start, 0, 180, k => Opacity = k, () =>
        {
            if (!_hiding) return;
            Hide();
            _frameTimer.Stop();
            _glass.Clear();
            _hiding = false;
        });
    }

    void LayoutCard()
    {
        if (_c == null) return;
        int w = S(340);
        _close.Bounds = new Rectangle(w - S(40), S(14), S(26), S(26));

        int y = S(52) + S(150) + S(8);
        _batteryTop = y;
        if (_c.Battery != null) y += S(46);
        _subtitleTop = y;
        y += S(22);
        _primary.Visible = _c.Primary != null;
        if (_c.Primary != null)
        {
            _primary.Text = _c.Primary;
            _primary.Enabled = true;
            _primary.Bounds = new Rectangle(S(22), y + S(10), w - S(44), S(38));
            y += S(10) + S(38);
        }
        y += S(20);
        ClientSize = new Size(w, y);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var t = Theme.Current;
        PaintBackdrop(g);
        if (_c == null) return;
        Draw.Smooth(g);

        int w = ClientSize.Width;
        Draw.Centered(g, _c.Title, Theme.Title(13f), new Rectangle(S(48), S(16), w - S(96), S(30)), t.Text);

        var imageRect = new RectangleF(S(70), S(52), w - S(140), S(150));
        Image? img = _c.Frames != null && _frame >= 0 && _frame < _c.Frames.Count ? _c.Frames[_frame] : _c.Still;
        Art.Device(g, img, imageRect, t, _c.Fallback);

        if (_c.Battery is ProximityMessage m)
        {
            int colW = (w - S(40)) / 3;
            int x = S(20), h = S(42), glyph = S(11);
            Draw.BatteryColumn(g, new Rectangle(x, _batteryTop, colW, h), "Left", m.Left, m.LeftCharging, t, glyph);
            Draw.BatteryColumn(g, new Rectangle(x + colW, _batteryTop, colW, h), "Right", m.Right, m.RightCharging, t, glyph);
            Draw.BatteryColumn(g, new Rectangle(x + colW * 2, _batteryTop, colW, h), "Case", m.Case, m.CaseCharging, t, glyph);
        }

        Draw.Centered(g, _c.Subtitle, _c.Warning ? Theme.BodyStrong(9.5f) : Theme.Body(9.25f),
            new Rectangle(S(20), _subtitleTop, w - S(40), S(22)), _c.Warning ? t.Red : t.SubText);
    }

    public void PaintBackdrop(Graphics g) => _glass.Paint(g, Location, ClientSize);

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            const int WS_EX_TOPMOST = 0x00000008, WS_EX_TOOLWINDOW = 0x00000080, WS_EX_NOACTIVATE = 0x08000000;
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Native.StylePopup(Handle);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _autoClose.Dispose();
            _frameTimer.Dispose();
            _tween.Dispose();
            _glass.Dispose();
        }
        base.Dispose(disposing);
    }
}
