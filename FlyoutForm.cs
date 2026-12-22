namespace PodBridge;

/// <summary>Control Center-style panel opened by left-clicking the tray icon.</summary>
internal sealed class FlyoutForm : Form, IBackdropHost
{
    readonly IconButton _gear = new(Glyph.Gear);
    readonly IconButton _sound = new(Glyph.Speaker);
    readonly ThemedToolTip _tips = new();
    readonly List<DeviceTile> _tiles = new();
    readonly Tween _tween = new();
    readonly Glass _glass = new();
    int _emptyTop;
    bool _empty;
    Point _rest;

    public DateTime LastHidden { get; private set; } = DateTime.MinValue;
    public event Action<DeviceState>? ToggleClicked;
    public event Action? SettingsClicked;

    int S(int v) => LogicalToDeviceUnits(v);

    public FlyoutForm()
    {
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        DoubleBuffered = true;
        KeyPreview = true;

        Controls.Add(_gear);
        Controls.Add(_sound);
        _tips.SetToolTip(_gear, "PodBridge Settings");
        _tips.SetToolTip(_sound, "Sound Settings");
        _gear.Click += (_, _) => { HideFlyout(); SettingsClicked?.Invoke(); };
        _sound.Click += (_, _) => { HideFlyout(); Shell.Open("ms-settings:sound"); };
        Deactivate += (_, _) => HideFlyout();
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) HideFlyout(); };
    }

    public void HideFlyout()
    {
        if (!Visible) return;
        _tween.Stop();
        Hide();
        LastHidden = DateTime.Now;
    }

    public void ShowFor(IReadOnlyList<DeviceState> devices, bool busy)
    {
        BackColor = Theme.Current.Window;
        Bind(devices, busy);
        var area = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1040);
        _rest = new Point(area.Right - Width - S(12), area.Bottom - Height - S(12));
        _glass.Apply(Handle);
        Opacity = 0;
        Location = new Point(_rest.X, _rest.Y + S(14));
        Show();
        Activate();
        Native.StylePopup(Handle);
        int startY = Location.Y;
        _tween.Run(0, 1, 200, k =>
        {
            Opacity = k;
            Location = new Point(_rest.X, (int)(startY + (_rest.Y - startY) * k));
        });
    }

    public void RefreshIfVisible(IReadOnlyList<DeviceState> devices, bool busy)
    {
        if (Visible) Bind(devices, busy);
    }

    void Bind(IReadOnlyList<DeviceState> devices, bool busy)
    {
        bool rebuild = _tiles.Count != devices.Count || _tiles.Where((tile, i) => tile.Device != devices[i]).Any();
        if (rebuild)
        {
            foreach (var tile in _tiles) tile.Dispose();
            _tiles.Clear();
            foreach (var d in devices)
            {
                var tile = new DeviceTile(d);
                tile.ToggleClicked += dev => ToggleClicked?.Invoke(dev);
                _tiles.Add(tile);
                Controls.Add(tile);
            }
        }

        int w = S(360);
        _gear.Bounds = new Rectangle(w - S(44), S(14), S(28), S(28));
        _sound.Bounds = new Rectangle(w - S(78), S(14), S(28), S(28));
        int y = S(52);
        _empty = devices.Count == 0;
        _emptyTop = y;
        if (_empty) y += S(64);
        foreach (var tile in _tiles)
        {
            tile.Bounds = new Rectangle(S(12), y, w - S(24), S(150));
            tile.Bind(busy, devices.Any(x => x != tile.Device && x.Connected));
            y += S(150) + S(10);
        }
        y += S(2);
        ClientSize = new Size(w, y);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e) => GlassCanvas.Paint(this, e, Render);

    void Render(Graphics g)
    {
        var t = Theme.Current;
        PaintBackdrop(g);
        Draw.Text(g, "AirPods", Theme.Title(14f), new Rectangle(S(20), S(14), S(200), S(28)), t.Text);
        if (_empty)
        {
            Draw.Text(g, "Connect a pair to this PC once from Windows Bluetooth settings, and it will appear here.",
                Theme.Body(9.25f), new Rectangle(S(20), _emptyTop, ClientSize.Width - S(40), S(56)), t.SubText,
                TextFormatFlags.WordBreak | TextFormatFlags.Left | TextFormatFlags.Top);
        }
    }

    public void PaintBackdrop(Graphics g) => _glass.Paint(g, ClientSize);
    public bool SeeThrough => _glass.Live;

    protected override CreateParams CreateParams
    {
        get
        {
            const int WS_EX_TOOLWINDOW = 0x00000080;
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TOOLWINDOW;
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
        if (disposing) { _tween.Dispose(); _tips.Dispose(); }
        base.Dispose(disposing);
    }
}

/// <summary>One pair in the flyout: image, name, status, battery and a Connect button.</summary>
internal sealed class DeviceTile : Control, IBackdropHost
{
    readonly PillButton _button = new("Connect") { FontSize = 9f };
    public DeviceState Device { get; }
    public event Action<DeviceState>? ToggleClicked;

    int S(int v) => LogicalToDeviceUnits(v);

    public DeviceTile(DeviceState device)
    {
        Device = device;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Controls.Add(_button);
        _button.Click += (_, _) => ToggleClicked?.Invoke(Device);
    }

    /// <param name="otherConnected">another pair is connected, so this one's button swaps to it</param>
    public void Bind(bool busy, bool otherConnected = false)
    {
        var t = Theme.Current;
        _button.Text = busy ? "Working…" : Device.Connected ? "Disconnect" : otherConnected ? "Switch" : "Connect";
        _button.Style = Device.Connected ? PillStyle.Secondary : PillStyle.Primary;
        _button.Enabled = !busy && Device.Profile.EndpointName != null;
        var size = _button.Measure(S(28));
        _button.Bounds = new Rectangle(Width - size.Width - S(14), S(18), size.Width, size.Height);
        Invalidate();
    }

    /// <summary>Connected → earbuds; case open nearby → open case; otherwise → closed case.</summary>
    internal static (Image? img, Pose pose) ImageFor(DeviceState d)
    {
        var imgs = ImageStore.For(d.Profile);
        if (d.Connected) return (imgs.Buds, Pose.Buds);
        bool caseOpenNearby = d.SeenWithin(TimeSpan.FromSeconds(15)) && d.Last is { InEarCount: 0 };
        if (caseOpenNearby) return (imgs.CaseOpen, Pose.OpenCase);
        return (imgs.CaseClosed, Pose.ClosedCase);
    }

    /// <summary>Glass from the flyout, then a slightly translucent card (like Control Center modules).</summary>
    public void PaintBackdrop(Graphics g)
    {
        var t = Theme.Current;
        Backdrop.PaintBehind(this, g);
        Draw.Smooth(g);
        var card = SeeThrough ? Color.FromArgb(t.Dark ? 215 : 225, t.Card) : t.Card;
        Draw.FillRounded(g, card, new RectangleF(0, 0, Width - 0.5f, Height - 0.5f), S(14));
    }

    public bool SeeThrough => Parent is IBackdropHost { SeeThrough: true };

    protected override void OnPaint(PaintEventArgs e) => GlassCanvas.Paint(this, e, Render);

    void Render(Graphics g)
    {
        var t = Theme.Current;
        PaintBackdrop(g);

        var (img, pose) = ImageFor(Device);
        Art.Device(g, img, new RectangleF(S(12), S(12), S(64), S(64)), t, pose);

        int textX = S(88);
        int textW = _button.Left - textX - S(8);
        Draw.Text(g, Device.Name, Theme.BodyStrong(10.5f), new Rectangle(textX, S(18), textW, S(22)), t.Text);

        bool nearby = Device.SeenWithin(TimeSpan.FromSeconds(15));
        string status = Device.Profile.EndpointName == null ? "Connect once to finish setup"
            : !Device.EndpointFound ? "Not paired with this PC"
            : Device.Connected ? "Connected"
            : nearby ? "Nearby" : "Not connected";
        Draw.Text(g, status, Theme.Body(9f), new Rectangle(textX, S(42), textW, S(20)), Device.Connected ? t.Green : t.SubText);

        using (var pen = new Pen(t.Divider))
            g.DrawLine(pen, S(14), S(88), Width - S(14), S(88));

        var m = Device.SeenWithin(TimeSpan.FromMinutes(2)) ? Device.Last : null;
        if (m == null)
        {
            Draw.Centered(g, "Open the case nearby to see battery", Theme.Body(9f), new Rectangle(S(14), S(96), Width - S(28), S(44)), t.SubText);
            return;
        }
        int colW = (Width - S(28)) / 3, y = S(98), h = S(42), glyph = S(10);
        Draw.BatteryColumn(g, new Rectangle(S(14), y, colW, h), "Left", m.Left, m.LeftCharging, t, glyph);
        Draw.BatteryColumn(g, new Rectangle(S(14) + colW, y, colW, h), "Right", m.Right, m.RightCharging, t, glyph);
        Draw.BatteryColumn(g, new Rectangle(S(14) + colW * 2, y, colW, h), "Case", m.Case, m.CaseCharging, t, glyph);
    }
}

/// <summary>macOS menu-style row with hover highlight.</summary>
internal sealed class MenuRow : PaintedControl
{
    public MenuRow(string text) { Text = text; Cursor = Cursors.Default; }

    protected override void OnPaint(PaintEventArgs e)
    {
        PaintParentBackground(e);
        var t = Theme.Current;
        var g = e.Graphics;
        Draw.Smooth(g);
        if (Hover) Draw.FillRounded(g, Pressed ? t.FillPressed : t.Fill, new RectangleF(0, 0, Width - 0.5f, Height - 0.5f), S(7));
        Draw.Text(g, Text, Theme.Body(9.75f), new Rectangle(S(14), 0, Width - S(28), Height), t.Text);
    }
}

internal static class Shell
{
    public static void Open(string target)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Event($"Couldn't open {target}: {ex.Message}"); }
    }
}
