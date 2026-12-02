namespace PodBridge;

/// <summary>What the Settings window needs from the app.</summary>
internal interface IAppHost
{
    AppSettings Settings { get; }
    IReadOnlyList<DeviceState> Devices { get; }
    void SettingsChanged();
    void ImagesChanged();
    void RenameDevice(DeviceState d, string name);
    void ForgetDevice(DeviceState d);
    void OpenImages(DeviceState d);
    void Calibrate();
    void ShowLog();
    void Restart();
    Updater Updates { get; }
    Task<string> DiagnosticsAsync();
    void Notify(string text);
    void Quit();
}

/// <summary>System Settings-style preferences window: sidebar + grouped rows.</summary>
internal sealed class SettingsForm : Form, IMessageFilter
{
    static readonly string[] Pages = { "General", "Automatic", "Nearby Detection", "Devices", "Advanced", "About" };

    // Same palette as Switchboard: grey for General and About, one colour for each other page.
    static readonly (string glyph, Color top, Color bottom)[] PageIcons =
    {
        (Glyphs.Gear, Color.FromArgb(0x8E, 0x8E, 0x93), Color.FromArgb(0x63, 0x63, 0x66)),
        (Glyphs.Bolt, Color.FromArgb(0xFF, 0xA9, 0x3A), Color.FromArgb(0xF0, 0x7A, 0x00)),
        (Glyphs.Nearby, Color.FromArgb(0x40, 0x9C, 0xFF), Color.FromArgb(0x00, 0x6E, 0xE6)),
        (Glyphs.Buds, Color.FromArgb(0xBF, 0x5A, 0xF2), Color.FromArgb(0x8E, 0x44, 0xD6)),
        (Glyphs.Sliders, Color.FromArgb(0x5E, 0xD3, 0x8A), Color.FromArgb(0x24, 0xA1, 0x50)),
        (Glyphs.Info, Color.FromArgb(0x8E, 0x8E, 0x93), Color.FromArgb(0x63, 0x63, 0x66)),
    };

    readonly IAppHost _host;
    readonly Panel _sidebar = new() { Dock = DockStyle.Left };
    readonly Panel _viewport = new() { Dock = DockStyle.Fill };
    readonly ScrollCanvas _content = new();
    readonly OverlayScrollBar _bar = new();
    readonly Tween _scrollTween = new();
    int _offset, _target;
    readonly List<NavItem> _nav = new();
    readonly SidebarHeader _header = new();
    readonly System.Windows.Forms.Timer _saveDebounce = new() { Interval = 400 };
    int _page;
    int _y;

    int S(int v) => LogicalToDeviceUnits(v);
    AppSettings Cfg => _host.Settings;

    public SettingsForm(IAppHost host, int page = 0)
    {
        _host = host;
        _page = page;
        AutoScaleMode = AutoScaleMode.None;
        Text = "PodBridge Settings";
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(S(800), S(580));
        Font = Theme.Body();
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!); } catch { }

        _sidebar.Width = S(210);
        _viewport.Controls.Add(_bar);
        _viewport.Controls.Add(_content);
        _bar.BringToFront();
        _bar.ScrollRequested += y => ScrollTo(y, animate: false);
        Controls.Add(_viewport);
        Controls.Add(_sidebar);
        Application.AddMessageFilter(this);

        _sidebar.Controls.Add(_header);
        for (int i = 0; i < Pages.Length; i++)
        {
            int index = i;
            var item = new NavItem(Pages[i], PageIcons[i].glyph, PageIcons[i].top, PageIcons[i].bottom);
            item.Click += (_, _) => BeginInvoke((MethodInvoker)(() => ShowPage(index)));
            _nav.Add(item);
            _sidebar.Controls.Add(item);
        }

        _saveDebounce.Tick += (_, _) => { _saveDebounce.Stop(); _host.SettingsChanged(); };
        Theme.Changed += OnThemeChanged;
        FormClosed += (_, _) =>
        {
            Theme.Changed -= OnThemeChanged;
            Application.RemoveMessageFilter(this);
            if (_saveDebounce.Enabled) { _saveDebounce.Stop(); _host.SettingsChanged(); }
        };
        Activated += (_, _) => { if (_page is 2 or 3) ShowPage(_page); }; // pick up calibration / new devices
        PerformLayout();
        ApplyTheme();
        ShowPage(_page);
    }

    void OnThemeChanged()
    {
        if (IsDisposed) return;
        BeginInvoke((MethodInvoker)(() => { ApplyTheme(); ShowPage(_page); }));
    }

    void ApplyTheme()
    {
        var t = Theme.Current;
        BackColor = t.Grouped;
        _content.BackColor = t.Grouped;
        _viewport.BackColor = t.Grouped;
        _bar.BackColor = t.Grouped;
        _sidebar.BackColor = t.Sidebar;
        if (IsHandleCreated) Native.DarkTitleBar(Handle, t.Dark);
        LayoutSidebar();
        _sidebar.Invalidate(true);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Native.DarkTitleBar(Handle, Theme.Current.Dark);
    }

    void LayoutSidebar()
    {
        _header.Bounds = new Rectangle(S(10), S(12), _sidebar.Width - S(20), S(44));
        _header.Invalidate();
        int y = S(70);
        for (int i = 0; i < _nav.Count; i++)
        {
            _nav[i].Bounds = new Rectangle(S(10), y, _sidebar.Width - S(20), S(36));
            _nav[i].Selected = i == _page;
            y += S(38);
        }
    }

    void Changed() { _saveDebounce.Stop(); _saveDebounce.Start(); }

    // ---- Page building -------------------------------------------------------------------

    void ShowPage(int index)
    {
        int keepOffset = index == _page ? _offset : 0; // rebuilding the same page shouldn't jump to the top
        _page = index;
        LayoutSidebar();
        _content.SuspendLayout();
        foreach (var c in _content.Controls.Cast<Control>().ToList()) c.Dispose();
        _content.Controls.Clear();
        _y = S(26);

        PageTitle(Pages[index]);
        switch (index)
        {
            case 0: BuildGeneral(); break;
            case 1: BuildAutomatic(); break;
            case 2: BuildNearby(); break;
            case 3: BuildDevices(); break;
            case 4: BuildAdvanced(); break;
            default: BuildAbout(); break;
        }
        // bottom padding so the last group isn't flush with the edge when scrolling
        _content.ResumeLayout();
        _content.Bounds = new Rectangle(0, 0, _viewport.ClientSize.Width, Math.Max(_viewport.ClientSize.Height, _y + S(24)));
        _bar.Bounds = new Rectangle(_viewport.ClientSize.Width - S(16), 0, S(16), _viewport.ClientSize.Height);
        _scrollTween.Stop();
        _offset = _target = Math.Min(keepOffset, MaxOffset);
        ApplyOffset();
    }

    int ContentWidth => _viewport.ClientSize.Width - S(56);

    // ---- Smooth scrolling with the overlay bar -------------------------------------------

    int MaxOffset => Math.Max(0, _content.Height - _viewport.ClientSize.Height);

    void ScrollTo(int y, bool animate)
    {
        _target = Math.Clamp(y, 0, MaxOffset);
        _bar.Flash();
        if (!animate)
        {
            _scrollTween.Stop();
            _offset = _target;
            ApplyOffset();
            return;
        }
        int from = _offset, to = _target;
        _scrollTween.Run(from, to, 180, k => { _offset = (int)Math.Round(k); ApplyOffset(); });
    }

    void ApplyOffset()
    {
        _content.Top = -_offset;
        _bar.Set(_content.Height, _viewport.ClientSize.Height, _offset);
        _viewport.Update();
    }

    /// <summary>Mouse wheel anywhere over the page scrolls it (even over text boxes and switches).</summary>
    public bool PreFilterMessage(ref Message m)
    {
        const int WM_MOUSEWHEEL = 0x020A;
        if (m.Msg != WM_MOUSEWHEEL || IsDisposed || !Visible) return false;
        if (Control.FromChildHandle(m.HWnd)?.FindForm() != this) return false;
        if (!_viewport.ClientRectangle.Contains(_viewport.PointToClient(Cursor.Position))) return false;
        if (MaxOffset == 0) return true;
        int delta = (short)(((long)m.WParam >> 16) & 0xFFFF);
        ScrollTo(_target - delta * S(64) / 120, animate: true);
        return true;
    }

    void PageTitle(string text)
    {
        AddLabel(text, Theme.Title(17f), Theme.Current.Text, S(34));
        _y += S(8);
    }

    void Caption(string text)
    {
        AddLabel(text, Theme.BodyStrong(9f), Theme.Current.SubText, S(22));
    }

    void Note(string text, int height = 40)
    {
        AddLabel(text, Theme.Body(8.75f), Theme.Current.SubText, S(height));
        _y += S(4);
    }

    void AddLabel(string text, Font font, Color color, int height)
    {
        var l = new Label
        {
            Text = text,
            Font = font,
            ForeColor = color,
            BackColor = Theme.Current.Grouped,
            AutoSize = false,
            Bounds = new Rectangle(S(30), _y, ContentWidth - S(4), height),
        };
        _content.Controls.Add(l);
        _y += height;
    }

    void Group(params SettingsRow[] rows)
    {
        var g = new GroupCard(rows) { Location = new Point(S(28), _y), Width = ContentWidth };
        g.PerformLayout();
        _content.Controls.Add(g);
        _y += g.Height + S(20);
    }

    ToggleSwitch Switch(bool value, Action<bool> set)
    {
        var sw = new ToggleSwitch(value) { Size = new Size(S(42), S(24)) };
        sw.CheckedChanged += (_, _) => { set(sw.Checked); Changed(); };
        return sw;
    }

    ValueSlider SliderFor(int min, int max, int value, Func<int, string> format, Action<int> set) =>
        new(min, max, value, format, v => { set(v); Changed(); }) { Size = new Size(S(250), S(26)) };

    PillButton Button(string text, Action onClick, PillStyle style = PillStyle.Secondary)
    {
        var b = new PillButton(text, style) { FontSize = 9f };
        b.Size = b.Measure(S(28));
        b.Click += (_, _) => onClick();
        return b;
    }

    Label ValueLabel(string text)
    {
        var l = new Label { Text = text, AutoSize = false, TextAlign = ContentAlignment.MiddleRight, Font = Theme.Body(9.25f), ForeColor = Theme.Current.SubText };
        l.Size = new Size(Math.Min(S(320), TextRenderer.MeasureText(text, l.Font).Width + S(8)), S(24));
        return l;
    }

    // ---- Pages -----------------------------------------------------------------------------

    void BuildGeneral()
    {
        Group(
            new SettingsRow("Open at login", "Starts quietly in the tray when you sign in.",
                Switch(Startup.IsEnabled, v => Startup.Set(v))),
            new SettingsRow("Keyboard shortcut", $"Ctrl+Alt+{Letter()} connects or disconnects your AirPods.",
                Switch(Cfg.Hotkey, v => Cfg.Hotkey = v)),
            new SettingsRow("Shortcut letter", null, LetterBox()));

        Caption("APPEARANCE");
        var modes = new[] { "Match Windows", "Light", "Dark" };
        var codes = new[] { "System", "Light", "Dark" };
        var look = new SegmentedControl(modes, modes[Math.Max(0, Array.IndexOf(codes, Cfg.Appearance ?? "System"))])
        {
            Size = new Size(S(345), S(30)),   // room for "Match Windows" in its third
        };
        look.SelectedChanged += v =>
        {
            Cfg.Appearance = codes[Array.IndexOf(modes, v)];
            Changed();
            Theme.Apply(Cfg.Appearance);
        };
        Group(
            new SettingsRow("Appearance", null, look),
            new SettingsRow("Frosted glass", "Blur what's behind the popup and the flyout.",
                Switch(Cfg.FrostedGlass, v => { Cfg.FrostedGlass = v; Glass.Enabled = v; })));

        Caption("TRAY ICON");
        var trayLooks = new[] { "Off" }.Concat(TrayBattery.Styles).ToArray();
        var trayLook = new SegmentedControl(trayLooks, Cfg.TrayBattery ? Cfg.TrayBatteryLook : "Off") { Size = new Size(S(300), S(30)) };
        trayLook.SelectedChanged += v =>
        {
            Cfg.TrayBattery = v != "Off";
            if (v != "Off") Cfg.TrayBatteryStyle = v;
            Changed();
        };
        Group(new SettingsRow("Battery on the tray icon", "While connected.", trayLook));
        Note("Ring fills around the icon, Bar sits under it, Number shows just the percentage, and Low only adds a dot when the battery runs low or is charging.", 40);

        Caption("POPUPS");
        Group(
            new SettingsRow("Offer to connect", "Show a card when your AirPods are nearby but not connected to this PC.",
                Switch(Cfg.NearbyPopup, v => Cfg.NearbyPopup = v)),
            new SettingsRow("Battery card when you open the case", "Only while the AirPods are connected to this PC.",
                Switch(Cfg.BatteryPopupOnCaseOpen, v => Cfg.BatteryPopupOnCaseOpen = v)),
            new SettingsRow("Tell me when my iPhone takes them", "Shows a card with Bring Back to move them to this PC again.",
                Switch(Cfg.MovedAwayCard, v => Cfg.MovedAwayCard = v)),
            new SettingsRow("After “Not now”, wait", null,
                SliderFor(1, 60, Cfg.SnoozeMinutes, v => $"{v} min", v => Cfg.SnoozeMinutes = v)));
    }

    string Letter()
    {
        char c = string.IsNullOrEmpty(Cfg.HotkeyLetter) ? 'A' : char.ToUpperInvariant(Cfg.HotkeyLetter[0]);
        return c is >= 'A' and <= 'Z' ? c.ToString() : "A";
    }

    Control LetterBox()
    {
        var t = Theme.Current;
        var box = new TextBox
        {
            Text = Letter(),
            MaxLength = 1,
            CharacterCasing = CharacterCasing.Upper,
            TextAlign = HorizontalAlignment.Center,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = t.Window,
            ForeColor = t.Text,
            Font = Theme.BodyStrong(10f),
            Width = S(40),
        };
        box.TextChanged += (_, _) =>
        {
            if (box.Text.Length == 1 && char.IsLetter(box.Text[0]))
            {
                Cfg.HotkeyLetter = box.Text;
                Changed();
            }
        };
        return box;
    }

    void BuildAutomatic()
    {
        Caption("EAR DETECTION");
        Group(
            new SettingsRow("Pause when you take AirPods out", "Resumes when you put them back in, for players PodBridge paused.",
                Switch(Cfg.EarDetection, v => Cfg.EarDetection = v)),
            new SettingsRow("Pause when", null, PauseWhenPicker()));

        Caption("HAND-OFF");
        Group(
            new SettingsRow("Release to iPhone when back in the case", "Disconnects from this PC so your iPhone can use them.",
                Switch(Cfg.AutoDisconnectInCase, v => Cfg.AutoDisconnectInCase = v)),
            new SettingsRow("Release after", null,
                SliderFor(3, 60, Cfg.AutoDisconnectSeconds, v => $"{v} s", v => Cfg.AutoDisconnectSeconds = v)),
            new SettingsRow("When you start playing", "Music and video players, not system sounds.",
                WhenPlayingPicker()));
        Note("Ask shows the Connect card. Connect switches automatically when your AirPods are in your ears, holding the audio for a moment so it doesn't play from the speakers.", 40);

        Caption("SOUND");
        Group(
            new SettingsRow("Use AirPods for sound when they connect", "Switches Windows' output to them, and back to your speakers when they disconnect.",
                Switch(Cfg.SwitchOutput, v => Cfg.SwitchOutput = v)));

        Caption("BATTERY");
        Group(
            new SettingsRow("Low battery alerts", "A Windows notification when an AirPod runs low.",
                Switch(Cfg.LowBatteryAlerts, v => Cfg.LowBatteryAlerts = v)),
            new SettingsRow("Alert at", null,
                SliderFor(5, 50, Cfg.LowBatteryPercent, v => $"{v}%", v => Cfg.LowBatteryPercent = v)));
    }

    SegmentedControl PauseWhenPicker()
    {
        var labels = new[] { "Either is out", "Both are out" };
        var seg = new SegmentedControl(labels, Cfg.PauseOnlyWhenBothOut ? labels[1] : labels[0]) { Size = new Size(S(260), S(30)) };
        seg.SelectedChanged += v => { Cfg.PauseOnlyWhenBothOut = v == labels[1]; Changed(); };
        return seg;
    }

    SegmentedControl WhenPlayingPicker()
    {
        var labels = new[] { "Off", "Ask", "Connect" };
        var seg = new SegmentedControl(labels, Cfg.WhenPlayingMode) { Size = new Size(S(230), S(30)) };
        seg.SelectedChanged += v =>
        {
            Cfg.WhenPlaying = v;
            Cfg.AutoConnectWhenPlaying = v == "Connect";
            Changed();
        };
        return seg;
    }

    void BuildNearby()
    {
        string calibrated = Cfg.CalibratedDeskRssi is int d ? $"Calibrated at your desk: {d} dBm." : "Not calibrated yet.";
        Group(
            new SettingsRow("Popup distance", "Further right = AirPods must be closer before PodBridge offers to connect.",
                SliderFor(-95, -40, Cfg.PopupMinRssi, v => $"{v} dBm", v => Cfg.PopupMinRssi = v)),
            new SettingsRow("Calibrate at your desk", calibrated,
                Button("Calibrate…", () => _host.Calibrate(), PillStyle.Primary)));
        Caption("WHILE LISTENING");
        var seg = new SegmentedControl(new[] { "Minimal", "Balanced", "Continuous" }, Cfg.ScanWhileListening ?? "Balanced")
        {
            Size = new Size(S(270), S(30)),
        };
        seg.SelectedChanged += v => { Cfg.ScanWhileListening = v; Changed(); };
        Group(
            new SettingsRow("Listen for AirPods", "Less often leaves more Bluetooth bandwidth for music. Balanced checks every 8 s.", seg));
        Note("If audio skips, try Minimal. Continuous gives the quickest pause when you take an AirPod out, but can cause skips on some Bluetooth adapters.", 40);

        Note("Signal strength varies with your Bluetooth adapter and where the PC sits, so calibrating gives the most reliable popups. " +
             "Readings are smoothed over a few seconds, so one strong blip can't trigger the card.", 56);
    }

    void BuildDevices()
    {
        if (_host.Devices.Count == 0)
        {
            Note("No AirPods yet. Connect a pair to this PC once from Windows Bluetooth settings while PodBridge is running, and it will be added here automatically.", 56);
            return;
        }
        foreach (var d in _host.Devices.ToList())
        {
            var dev = d;
            Caption(d.Name.ToUpperInvariant());
            var chart = new BatteryChart(BatteryHistory.For(d.Profile)) { Location = new Point(S(28), _y), Width = ContentWidth };
            chart.Height = chart.PreferredHeight;
            _content.Controls.Add(chart);
            _y += chart.Height + S(12);
            Group(
                new SettingsRow("Name", null, NameBox(dev)),
                new SettingsRow("Model ID", ProximityMessage.KnownName(d.Profile.ModelHex) ?? "Learned from its Bluetooth broadcast",
                    ValueLabel(d.Profile.ModelHex ?? "—")),
                new SettingsRow("Windows device", null, ValueLabel(d.Profile.EndpointName ?? "Connect once to finish setup")),
                new SettingsRow("Earbuds", "Shown while connected.", Picker(dev, ImageSlot.Buds, Pose.Buds)),
                new SettingsRow("Open case", "Shown when the case is opened nearby, and on the Connect card.", Picker(dev, ImageSlot.CaseOpen, Pose.OpenCase)),
                new SettingsRow("Closed case", "Shown while not connected.", Picker(dev, ImageSlot.CaseClosed, Pose.ClosedCase)),
                new SettingsRow("Tray icon", "Shown in the taskbar while connected. Small, simple shapes work best.", Picker(dev, ImageSlot.Tray, Pose.Buds)),
                new SettingsRow("Forget this pair", "It will be added again the next time it connects to this PC.",
                    Button("Forget", () =>
                    {
                        _host.ForgetDevice(dev);
                        BeginInvoke((MethodInvoker)(() => ShowPage(_page)));
                    }, PillStyle.Destructive)));
            if (ImageStore.HasBuiltIn(d.Profile.ModelHex))
                Note($"PodBridge includes images for {ProximityMessage.KnownName(d.Profile.ModelHex) ?? "this model"}. Choose your own to replace any of them; Reset brings the built-in one back.", 40);
        }
        Note("Each pair needs its own Bluetooth name in Windows. If two pairs share a name, rename one on your iPhone and pair it with this PC again.", 40);
    }

    ImagePicker Picker(DeviceState d, ImageSlot slot, Pose pose)
    {
        var imgs = ImageStore.For(d.Profile);
        var img = imgs.Get(slot);
        // Remove only applies to the user's own image; with a built-in image for this model it's "Reset".
        string? removeLabel = !imgs.Custom.Contains(slot) ? null
            : ImageStore.HasBuiltIn(d.Profile.ModelHex) ? "Reset" : "Remove";
        var picker = new ImagePicker(img, pose, slot == ImageSlot.Tray, removeLabel);
        picker.Size = new Size(S(250), S(44));
        picker.ChooseClicked += () =>
        {
            using var dlg = new OpenFileDialog
            {
                Title = $"Choose {SlotName(slot)} image for {d.Name}",
                Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|All files|*.*",
            };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            string? error = ImageStore.SetImage(d.Profile, slot, dlg.FileName);
            if (error != null)
            {
                MessageBox.Show(this, error, "PodBridge", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            _host.ImagesChanged();
            BeginInvoke((MethodInvoker)(() => ShowPage(_page)));
        };
        picker.RemoveClicked += () =>
        {
            ImageStore.RemoveImage(d.Profile, slot);
            _host.ImagesChanged();
            BeginInvoke((MethodInvoker)(() => ShowPage(_page)));
        };
        return picker;
    }

    static string SlotName(ImageSlot slot) => slot switch
    {
        ImageSlot.Buds => "an earbuds",
        ImageSlot.CaseOpen => "an open-case",
        ImageSlot.CaseClosed => "a closed-case",
        _ => "a tray icon",
    };

    Control NameBox(DeviceState d)
    {
        var t = Theme.Current;
        var box = new TextBox
        {
            Text = d.Name,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = t.Window,
            ForeColor = t.Text,
            Font = Theme.Body(9.75f),
            Width = S(220),
        };
        void Commit()
        {
            string name = box.Text.Trim();
            if (name.Length > 0 && name != d.Name) _host.RenameDevice(d, name);
        }
        box.Leave += (_, _) => Commit();
        box.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            Commit();
            BeginInvoke((MethodInvoker)(() => ShowPage(_page)));
        };
        return box;
    }

    void BuildAdvanced()
    {
        Group(
            new SettingsRow("Scan log", "Everything PodBridge hears and does, live.", Button("Open", () => _host.ShowLog())),
            new SettingsRow("Copy diagnostics", "Versions, your Bluetooth adapter, pairs and recent log, for a bug report. Includes your AirPods' names.",
                Button("Copy", async () =>
                {
                    try
                    {
                        Clipboard.SetText(await _host.DiagnosticsAsync());
                        _host.Notify("Diagnostics copied. Paste them into a GitHub issue or a message.");
                    }
                    catch (Exception ex) { _host.Notify("Couldn't copy diagnostics: " + ex.Message); }
                })),
            new SettingsRow("Save Bluetooth broadcasts to the log file", "Useful for troubleshooting; the file is capped at 5 MB.",
                Switch(Cfg.LogAdvertisementsToFile, v => { Cfg.LogAdvertisementsToFile = v; Log.WriteAdvertisementsToFile = v; })),
            new SettingsRow("Settings file", "For values not shown here. Restart PodBridge after editing.",
                Button("Open", () => { _host.SettingsChanged(); Shell.Open(AppSettings.FilePath); })),
            new SettingsRow("Restart PodBridge", null, Button("Restart", () => _host.Restart())));
    }

    void BuildAbout()
    {
        var art = new AboutArt { Bounds = new Rectangle(S(28), _y, ContentWidth, S(250)), BackColor = Theme.Current.Grouped };
        _content.Controls.Add(art);
        _y += S(262);
        if (WhatsNew.Current is { } notes)
        {
            Caption($"WHAT'S NEW IN {WhatsNew.Version}");
            Group(notes.Select(n => new SettingsRow(n, null, null)).ToArray());
        }
        var updates = _host.Updates;
        Group(updates.Enabled
            ? [new SettingsRow("Update automatically", "Checks every 4 hours and installs when no AirPods are connected.",
                    Switch(Cfg.AutoUpdate, v => Cfg.AutoUpdate = v)),
               UpdatesRow()]
            : [UpdatesRow()]);
        Group(
            new SettingsRow("Settings and log", AppSettings.Dir, Button("Open Folder", () => Shell.Open(AppSettings.Dir))),
            new SettingsRow("Quit PodBridge", "Your AirPods stay connected; popups and auto-pause stop.",
                Button("Quit", () => { Close(); _host.Quit(); })));
    }

    SettingsRow UpdatesRow()
    {
        var u = _host.Updates;
        if (!u.Enabled)
            return new SettingsRow("Updates", "Off for this copy. Install PodBridge with Setup to get updates automatically.", null);
        if (u.Ready != null)
            return new SettingsRow("Updates", $"Version {u.Ready.Version} is downloaded.",
                Button("Restart to Update", () => u.InstallNow(), PillStyle.Primary));
        if (u.Available is string available)
        {
            PillButton? update = null;
            update = Button("Update and Restart", async () =>
            {
                update!.ShowBusy("Downloading…");
                string result = await u.UpdateNowAsync();
                if (IsDisposed) return;
                if (result.Length > 0) { _host.Notify(result); if (_page == 5) ShowPage(5); }
            }, PillStyle.Primary);
            return new SettingsRow("Updates", $"Version {available} is available.", update);
        }
        PillButton? check = null;
        check = Button("Check Now", async () =>
        {
            check!.ShowBusy("Checking for Updates…");
            var shown = Task.Delay(800);   // long enough to see, even when GitHub answers instantly
            string result = await u.CheckAsync();
            await shown;
            if (IsDisposed) return;
            if (_page == 5) ShowPage(5);
            _host.Notify(result);
        });
        return new SettingsRow("Updates", "Look for a newer version now.", check);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _saveDebounce.Dispose(); _scrollTween.Dispose(); }
        base.Dispose(disposing);
    }
}

/// <summary>Sidebar navigation item.</summary>
internal sealed class NavItem : PaintedControl
{
    bool _selected;
    public bool Selected { get => _selected; set { _selected = value; Invalidate(); } }

    readonly string _glyph;
    readonly Color _top, _bottom;

    public NavItem(string text, string glyph, Color top, Color bottom)
    {
        Text = text;
        _glyph = glyph;
        _top = top;
        _bottom = bottom;
        Cursor = Cursors.Default;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var t = Theme.Current;
        var g = e.Graphics;
        g.Clear(t.Sidebar);
        Draw.Smooth(g);
        var r = new RectangleF(0, 0, Width - 0.5f, Height - 0.5f);
        if (_selected) Draw.FillRounded(g, t.Accent, r, S(8));
        else if (Hover) Draw.FillRounded(g, t.Selection, r, S(8));
        int tile = S(22);
        Glyphs.Tile(g, new RectangleF(S(8), (Height - tile) / 2f, tile, tile), _glyph, _top, _bottom);
        Draw.Text(g, Text, _selected ? Theme.BodyStrong(9.75f) : Theme.Body(9.75f), new Rectangle(S(40), 0, Width - S(48), Height),
            _selected ? Color.White : t.Text);
    }
}

/// <summary>App icon and name at the top of the sidebar.</summary>
internal sealed class SidebarHeader : Control
{
    int S(int v) => LogicalToDeviceUnits(v);

    public SidebarHeader()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var t = Theme.Current;
        var g = e.Graphics;
        g.Clear(t.Sidebar);
        Draw.Smooth(g);
        int icon = S(32);
        AppArt.DrawIcon(g, new RectangleF(S(4), (Height - icon) / 2f, icon, icon));
        Draw.Text(g, "PodBridge", Theme.Title(11.5f), new Rectangle(S(46), 0, Width - S(46), Height), t.Text);
    }
}

/// <summary>Rounded group of rows separated by inset dividers.</summary>
internal sealed class GroupCard : Control
{
    readonly SettingsRow[] _rows;
    int S(int v) => LogicalToDeviceUnits(v);

    public GroupCard(SettingsRow[] rows)
    {
        _rows = rows;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        foreach (var r in rows) Controls.Add(r);
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        int pad = S(4), y = pad;
        foreach (var r in _rows)
        {
            r.Bounds = new Rectangle(pad, y, Width - pad * 2, r.PreferredHeight);
            y += r.PreferredHeight;
        }
        int h = y + pad;
        if (Height != h) Height = h;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var t = Theme.Current;
        var g = e.Graphics;
        g.Clear(t.Grouped);
        Draw.Smooth(g);
        Draw.FillRounded(g, t.Card, new RectangleF(0, 0, Width - 0.5f, Height - 0.5f), S(10));
        using var pen = new Pen(t.Divider);
        for (int i = 0; i < _rows.Length - 1; i++)
        {
            int y = _rows[i].Bottom;
            g.DrawLine(pen, S(18), y, Width - S(4), y);
        }
    }
}

/// <summary>Title (+ optional detail) on the left, a control on the right.</summary>
internal sealed class SettingsRow : Control
{
    readonly string _title;
    readonly string? _detail;
    readonly Control? _accessory;
    int S(int v) => LogicalToDeviceUnits(v);

    public int PreferredHeight => _detail == null ? S(46) : S(60);

    public SettingsRow(string title, string? detail, Control? accessory)
    {
        _title = title;
        _detail = detail;
        _accessory = accessory;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Current.Card;
        if (accessory != null) Controls.Add(accessory);
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_accessory != null)
            _accessory.Location = new Point(Width - _accessory.Width - S(14), (Height - _accessory.Height) / 2);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var t = Theme.Current;
        var g = e.Graphics;
        g.Clear(t.Card);
        int right = _accessory != null ? _accessory.Left - S(16) : Width - S(14);
        int w = Math.Max(S(40), right - S(14));
        if (_detail == null)
        {
            Draw.Text(g, _title, Theme.Body(9.75f), new Rectangle(S(14), 0, w, Height), t.Text);
        }
        else
        {
            Draw.Text(g, _title, Theme.Body(9.75f), new Rectangle(S(14), S(9), w, S(22)), t.Text);
            Draw.Text(g, _detail, Theme.Body(8.5f), new Rectangle(S(14), S(31), w, S(20)), t.SubText);
        }
    }
}

/// <summary>Slider with its value written to the right.</summary>
internal sealed class ValueSlider : Control
{
    readonly Slider _slider;
    readonly Func<int, string> _format;
    int S(int v) => LogicalToDeviceUnits(v);

    public ValueSlider(int min, int max, int value, Func<int, string> format, Action<int> changed)
    {
        _format = format;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        _slider = new Slider(min, max, value);
        _slider.ValueChanged += (_, _) => { changed(_slider.Value); Invalidate(); };
        Controls.Add(_slider);
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        _slider.Bounds = new Rectangle(0, 0, Width - S(70), Height);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var t = Theme.Current;
        e.Graphics.Clear(BackColor);
        Draw.Text(e.Graphics, _format(_slider.Value), Theme.Body(9.25f), new Rectangle(Width - S(64), 0, S(64), Height), t.SubText,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
    }
}

/// <summary>About page header.</summary>
internal sealed class AboutArt : Control
{
    int S(int v) => LogicalToDeviceUnits(v);

    public AboutArt()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var t = Theme.Current;
        var g = e.Graphics;
        g.Clear(BackColor);
        Draw.Smooth(g);
        int icon = S(104);
        AppArt.DrawIcon(g, new RectangleF((Width - icon) / 2f, S(6), icon, icon));
        string version = typeof(AboutArt).Assembly.GetName().Version?.ToString(3) ?? "";
        Draw.Centered(g, "PodBridge", Theme.Title(18f), new Rectangle(0, S(120), Width, S(34)), t.Text);
        Draw.Centered(g, $"Version {version}", Theme.Body(9.25f), new Rectangle(0, S(154), Width, S(20)), t.SubText);
        Draw.Centered(g, "Makes AirPods feel at home on Windows: connect when you open the case,", Theme.Body(9.5f), new Rectangle(0, S(186), Width, S(22)), t.SubText);
        Draw.Centered(g, "see battery levels, and pause when you take one out.", Theme.Body(9.5f), new Rectangle(0, S(208), Width, S(22)), t.SubText);
    }
}

/// <summary>Thumbnail + Choose… / Remove, for one image slot.</summary>
internal sealed class ImagePicker : Control
{
    readonly Image? _image;
    readonly Pose _pose;
    readonly bool _small;
    readonly PillButton _choose = new("Choose…", PillStyle.Secondary) { FontSize = 9f };
    readonly PillButton _remove;

    public event Action? ChooseClicked, RemoveClicked;

    int S(int v) => LogicalToDeviceUnits(v);

    public ImagePicker(Image? image, Pose pose, bool small, string? removeLabel)
    {
        _remove = new PillButton(removeLabel ?? "Remove", removeLabel == "Reset" ? PillStyle.Secondary : PillStyle.Destructive) { FontSize = 9f };
        _image = image;
        _pose = pose;
        _small = small;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Controls.Add(_choose);
        Controls.Add(_remove);
        _remove.Visible = removeLabel != null;
        _choose.Click += (_, _) => ChooseClicked?.Invoke();
        _remove.Click += (_, _) => RemoveClicked?.Invoke();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        int h = S(28), y = (Height - h) / 2;
        var cs = _choose.Measure(h);
        var rs = _remove.Measure(h);
        int x = Width;
        if (_remove.Visible)
        {
            x -= rs.Width;
            _remove.Bounds = new Rectangle(x, y, rs.Width, h);
            x -= S(6);
        }
        x -= cs.Width;
        _choose.Bounds = new Rectangle(x, y, cs.Width, h);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var t = Theme.Current;
        var g = e.Graphics;
        g.Clear(BackColor);
        Draw.Smooth(g);
        int box = S(40);
        int x = _choose.Left - box - S(12);
        var r = new RectangleF(x, (Height - box) / 2f, box, box);
        Draw.FillRounded(g, t.Dark ? t.Fill : t.Grouped, r, S(8));
        var inner = RectangleF.Inflate(r, -S(4), -S(4));
        if (_image == null && _small)
            Draw.Centered(g, "—", Theme.Body(9f), Rectangle.Round(r), t.SubText);
        else
            Art.Device(g, _image, inner, t, _pose);
    }
}

/// <summary>The page content; moved up and down by the scroll offset.</summary>
internal sealed class ScrollCanvas : Panel
{
    public ScrollCanvas()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
    }
}

/// <summary>
/// macOS-style overlay scroll bar: a thin rounded thumb with no track or arrows. Appears while
/// scrolling, fades out after a moment, widens on hover, and can be dragged or clicked.
/// </summary>
internal sealed class OverlayScrollBar : Control
{
    int _content, _view, _offset;
    float _alpha;
    bool _hover, _drag;
    int _dragStartY, _dragStartOffset;
    DateTime _lastActivity = DateTime.MinValue;
    readonly System.Windows.Forms.Timer _fade = new() { Interval = 16 };

    public event Action<int>? ScrollRequested;

    int S(int v) => LogicalToDeviceUnits(v);

    public OverlayScrollBar()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        _fade.Tick += (_, _) =>
        {
            bool show = _hover || _drag || DateTime.Now - _lastActivity < TimeSpan.FromMilliseconds(1100);
            float target = show ? 1f : 0f;
            _alpha += (target - _alpha) * (show ? 0.35f : 0.12f);
            if (Math.Abs(target - _alpha) < 0.01f)
            {
                _alpha = target;
                if (!show) _fade.Stop();
            }
            Invalidate();
        };
    }

    bool Scrollable => _content > _view && _view > 0;

    public void Set(int content, int view, int offset)
    {
        _content = content;
        _view = view;
        _offset = offset;
        Invalidate();
    }

    /// <summary>Show the bar briefly (called whenever the page scrolls).</summary>
    public void Flash()
    {
        if (!Scrollable) return;
        _lastActivity = DateTime.Now;
        _fade.Start();
    }

    float TrackTop => S(6);
    float TrackHeight => Height - S(12);

    RectangleF Thumb()
    {
        if (!Scrollable) return RectangleF.Empty;
        float h = Math.Max(S(36), TrackHeight * _view / _content);
        float y = TrackTop + (TrackHeight - h) * _offset / Math.Max(1, _content - _view);
        float w = _hover || _drag ? S(9) : S(6);
        return new RectangleF(Width - w - S(4), y, w, h);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var t = Theme.Current;
        g.Clear(BackColor);
        if (!Scrollable || _alpha <= 0.01f) return;
        Draw.Smooth(g);
        var thumb = Thumb();
        var ink = t.Dark ? Color.White : Color.Black;
        if (_hover || _drag)
        {
            // Faint track on hover, like macOS.
            var track = new RectangleF(thumb.X - S(2), TrackTop - S(2), thumb.Width + S(4), TrackHeight + S(4));
            Draw.FillRounded(g, Color.FromArgb((int)(_alpha * (t.Dark ? 22 : 16)), ink), track, track.Width / 2);
        }
        int a = (int)(_alpha * (_drag ? (t.Dark ? 170 : 140) : _hover ? (t.Dark ? 140 : 115) : (t.Dark ? 105 : 85)));
        Draw.FillRounded(g, Color.FromArgb(a, ink), thumb, thumb.Width / 2);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Flash(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _lastActivity = DateTime.Now; _fade.Start(); base.OnMouseLeave(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!Scrollable || e.Button != MouseButtons.Left) return;
        var thumb = Thumb();
        if (e.Y >= thumb.Top && e.Y <= thumb.Bottom)
        {
            _drag = true;
            _dragStartY = e.Y;
            _dragStartOffset = _offset;
            Capture = true;
        }
        else
        {
            // Click above/below the thumb: jump a page.
            ScrollRequested?.Invoke(_offset + (e.Y < thumb.Top ? -_view : _view) * 9 / 10);
        }
        Flash();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_drag) return;
        var thumb = Thumb();
        float free = Math.Max(1, TrackHeight - thumb.Height);
        int offset = _dragStartOffset + (int)((e.Y - _dragStartY) * (_content - _view) / free);
        ScrollRequested?.Invoke(offset);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!_drag) return;
        _drag = false;
        Capture = false;
        Flash();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _fade.Dispose();
        base.Dispose(disposing);
    }
}

/// <summary>Apple-style segmented control.</summary>
internal sealed class SegmentedControl : PaintedControl
{
    readonly string[] _options;
    int _selected;
    int _hoverIndex = -1;

    public event Action<string>? SelectedChanged;

    public SegmentedControl(string[] options, string selected)
    {
        _options = options;
        _selected = Math.Max(0, Array.FindIndex(options, o => o.Equals(selected, StringComparison.OrdinalIgnoreCase)));
        Cursor = Cursors.Default;
    }

    int IndexAt(int x) => Math.Clamp(x * _options.Length / Math.Max(1, Width), 0, _options.Length - 1);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int i = IndexAt(e.X);
        if (i != _hoverIndex) { _hoverIndex = i; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e) { _hoverIndex = -1; base.OnMouseLeave(e); }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left || !ClientRectangle.Contains(e.Location)) return;
        int i = IndexAt(e.X);
        if (i == _selected) return;
        _selected = i;
        Invalidate();
        SelectedChanged?.Invoke(_options[i]);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        PaintParentBackground(e);
        var t = Theme.Current;
        var g = e.Graphics;
        Draw.Smooth(g);
        var r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        Draw.FillRounded(g, t.Fill, r, S(8));
        float w = r.Width / _options.Length;
        for (int i = 0; i < _options.Length; i++)
        {
            var cell = new RectangleF(r.X + w * i, r.Y, w, r.Height);
            if (i == _selected)
            {
                var pill = RectangleF.Inflate(cell, -S(2), -S(2));
                using (var shadow = new SolidBrush(Color.FromArgb(t.Dark ? 60 : 25, 0, 0, 0)))
                using (var sp = Draw.Rounded(new RectangleF(pill.X, pill.Y + 1, pill.Width, pill.Height), S(6)))
                    g.FillPath(shadow, sp);
                Draw.FillRounded(g, t.Dark ? Color.FromArgb(99, 99, 102) : Color.White, pill, S(6));
            }
            else if (i == _hoverIndex)
            {
                Draw.FillRounded(g, t.FillPressed, RectangleF.Inflate(cell, -S(2), -S(2)), S(6));
            }
            Draw.Centered(g, _options[i], i == _selected ? Theme.BodyStrong(9f) : Theme.Body(9f), Rectangle.Round(cell), t.Text);
        }
    }
}
