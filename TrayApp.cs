using System.Diagnostics;
using Windows.Devices.Bluetooth.Advertisement;

namespace PodBridge;

internal enum PopupMode { None, Offer, Info, LowBattery }

/// <summary>Ties everything together: tray, scanner, connections, popup, flyout, ear detection.</summary>
internal sealed class TrayApp : ApplicationContext, IAppHost
{
    static readonly string Version = typeof(TrayApp).Assembly.GetName().Version?.ToString(3) ?? "0.12.5";

    readonly AppSettings _s;
    readonly Control _ui = new();
    readonly NotifyIcon _tray = new();
    readonly ContextMenuStrip _menu = new();
    readonly AirPodsScanner _scanner;
    readonly MediaControl _media = new();
    readonly PopupForm _popup = new();
    readonly FlyoutForm _flyout = new();
    readonly System.Windows.Forms.Timer _tick = new() { Interval = 2000 };
    Icon _iconIdle = TrayIcons.Make(false);
    Icon _iconConnected = TrayIcons.Make(true);
    HotkeyWindow? _hotkey;
    LogForm? _logForm;
    CalibrationForm? _calibration;
    SettingsForm? _settingsForm;
    readonly Updater _updater = new();

    // Pair learning: a model must win several times in a row while one unknown pair is connected.
    readonly Dictionary<string, int> _learnVotes = new(StringComparer.OrdinalIgnoreCase);
    string? _learnEndpoint;
    DateTime _learnStarted = DateTime.MinValue;

    readonly List<DeviceState> _devices = new();
    readonly Dictionary<ulong, Sighting> _recent = new();
    readonly Dictionary<ulong, (DateTime time, string key)> _lastLogged = new();
    List<BluetoothAudio.EndpointInfo> _endpoints = new();

    bool _busy, _considering, _audioErrorLogged;
    PopupMode _popupMode;
    DeviceState? _popupDevice;
    DeviceState? _popupBackup;   // the other pair offered on a low-battery card
    DateTime _lastAutoConnect = DateTime.MinValue;

    // "Connect when you start playing": watches for media apps switching to Playing.
    readonly System.Windows.Forms.Timer _mediaTick = new() { Interval = 1000 };

    // Scan in short bursts while connected so the Bluetooth radio has time for the audio stream.
    readonly System.Windows.Forms.Timer _dutyTick = new() { Interval = 250 };
    readonly DateTime _dutyEpoch = DateTime.Now;
    string? _lastDutyMode;
    DateTime _lastDutyStart = DateTime.MinValue;
    HashSet<string>? _playingBefore;   // null = no baseline yet
    bool _mediaPolling;
    DateTime _lastScannerRestart = DateTime.MinValue;

    public TrayApp()
    {
        _s = AppSettings.Load();
        Theme.Apply(_s.Appearance);
        _scanner = new AirPodsScanner(_s.ActiveScanning);
        Log.WriteAdvertisementsToFile = _s.LogAdvertisementsToFile;
        Glass.Enabled = _s.FrostedGlass;
        _ = _ui.Handle; // so background events can be marshalled to this thread

        foreach (var p in _s.Devices)
        {
            _devices.Add(new DeviceState(p));
            ImageStore.EnsureFolder(p);
        }

        _tray.ContextMenuStrip = _menu;
        _tray.Icon = _iconIdle;
        _tray.Text = "PodBridge";
        _tray.Visible = true;
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ToggleFlyout(); };
        _menu.Renderer = new MenuRenderer();
        _menu.ShowImageMargin = false;
        _menu.ShowCheckMargin = true;
        _menu.Opening += (_, _) => BuildMenu();
        BuildMenu();

        Theme.Hook();
        Presence.Start();
        Theme.Changed += () => Post(OnThemeChanged);

        _popup.PrimaryClicked += OnPopupPrimary;
        _popup.Dismissed += OnPopupDismissed;
        _flyout.ToggleClicked += d => ToggleConnection(d);
        _flyout.SettingsClicked += () => OpenSettings();

        _scanner.Seen += s => Post(() => OnSighting(s));
        _scanner.StatusChanged += msg => Post(() => Log.Event(msg));
        _tick.Tick += (_, _) => OnTick();
        _mediaTick.Tick += (_, _) => PollMedia();
        _dutyTick.Tick += (_, _) => UpdateScanDuty();

        Log.Event($"PodBridge {Version} started. Settings file: {AppSettings.FilePath}");
        if (WhatsNew.ShouldShow(_s))
            Balloon($"PodBridge updated to {Version}", WhatsNew.Current![0] + " Click to see what's new.", () => OpenSettings(5), 10000);
        _s.Save();
        _tray.BalloonTipClicked += (_, _) => { var a = _balloonClick; _balloonClick = null; a?.Invoke(); };
        _tray.BalloonTipClosed += (_, _) => _balloonClick = null;
        foreach (var d in _devices)
            Log.Event($"Device \"{d.Name}\": model {d.Profile.ModelHex ?? "?"}, Windows name {d.Profile.EndpointName ?? "(not learned yet)"}.");
        if (_devices.Count == 0)
            Log.Event("No AirPods set up yet. Connect a pair to this PC once and PodBridge will add it.");

        RefreshEndpoints();
        _scanner.Start();
        _tick.Start();
        _mediaTick.Start();
        _dutyTick.Start();
        ApplyHotkey();
        UpdateUi();

        // Install downloaded updates only while no AirPods are connected and no window is open.
        _updater.Automatic = () => _s.AutoUpdate;
        _updater.FoundUpdate += v =>
        {
            if (_s.NotifiedUpdate == v) return;   // say so once per version
            _s.NotifiedUpdate = v;
            _s.Save();
            Balloon($"PodBridge {v} is available", "Click to see the update in Settings.", () => OpenSettings(5), 10000);
        };
        _updater.CanRestartNow = () => !_devices.Any(d => d.Connected) && !_popup.Visible && !_flyout.Visible
            && (_settingsForm == null || _settingsForm.IsDisposed);
        _updater.ExitApp = () => { _s.Save(); ExitThread(); };
    }

    /// <summary>A Windows notification; <paramref name="onClick"/> runs if you click it.</summary>
    void Balloon(string title, string text, Action? onClick = null, int ms = 4000, ToolTipIcon icon = ToolTipIcon.Info)
    {
        _balloonClick = onClick;
        _tray.ShowBalloonTip(ms, title, text, icon);
    }

    void Post(Action a)
    {
        try { if (!_ui.IsDisposed) _ui.BeginInvoke((MethodInvoker)(() => a())); } catch { }
    }

    // ---- Menu --------------------------------------------------------------------------

    void BuildMenu()
    {
        _menu.Items.Clear();
        _menu.Font = Theme.Body(9.75f);
        if (_devices.Count == 0)
            _menu.Items.Add(new ToolStripMenuItem("No AirPods set up yet") { Enabled = false });

        foreach (var d in _devices)
        {
            var dev = d;
            var m = d.SeenWithin(TimeSpan.FromMinutes(2)) ? d.Last : null;
            string right = _busy ? "…"
                : m?.Left is int l && m.Right is int r ? $"{Math.Min(l, r)}%"
                : d.Connected ? "Connected" : StatusText(d) == "not connected" ? "" : StatusText(d);
            var item = new ToolStripMenuItem(d.Name, null, (_, _) => ToggleConnection(dev))
            {
                Checked = d.Connected,
                Enabled = !_busy && d.Profile.EndpointName != null,
                ShortcutKeyDisplayString = right,
                ToolTipText = d.Connected ? "Click to disconnect"
                    : _devices.Any(x => x.Connected) ? "Click to switch to this pair" : "Click to connect",
            };
            _menu.Items.Add(item);
        }
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("Settings…", null, (_, _) => OpenSettings());
        _menu.Items.Add("Scan Log…", null, (_, _) => ShowLog());
        if (_updater.Ready is { } ready)
            _menu.Items.Add($"Restart to update to {ready.Version}", null, (_, _) => _updater.InstallNow());
        else if (_updater.Available is string available)
            _menu.Items.Add($"Update to {available}", null, async (_, _) =>
            {
                string result = await _updater.UpdateNowAsync();
                if (result.Length > 0) Notify(result);
            });
        else if (_updater.Enabled)
            _menu.Items.Add("Check for Updates", null, async (_, _) =>
                Notify(await _updater.CheckAsync()));
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("Quit PodBridge", null, (_, _) => ExitThread());
    }

    void OnThemeChanged()
    {
        var oldIdle = _iconIdle;
        var oldConnected = _iconConnected;
        _iconIdle = TrayIcons.Make(false);
        _iconConnected = TrayIcons.Make(true);
        _tray.Icon = _iconIdle;
        UpdateUi();
        oldIdle.Dispose();
        oldConnected.Dispose();
        if (_flyout.Visible) _flyout.HideFlyout();
        _popup.BackColor = Theme.Current.Window;
        _popup.Invalidate(true);
    }

    void OpenSettings(int page = 0)
    {
        if (_settingsForm != null && !_settingsForm.IsDisposed)
        {
            if (_settingsForm.WindowState == FormWindowState.Minimized) _settingsForm.WindowState = FormWindowState.Normal;
            _settingsForm.Activate();
            return;
        }
        _settingsForm = new SettingsForm(this, page);
        _settingsForm.Show();
    }

    // ---- IAppHost (Settings window) ------------------------------------------------------

    public AppSettings Settings => _s;
    public IReadOnlyList<DeviceState> Devices => _devices;

    public void ImagesChanged()
    {
        UpdateUi();
        RefreshFlyout();
    }

    public void SettingsChanged()
    {
        Glass.Enabled = _s.FrostedGlass;
        _s.Save();
        ApplyHotkey();
        UpdateUi();
    }

    public void RenameDevice(DeviceState d, string name)
    {
        string oldFolder = ImageStore.FolderFor(d.Profile);
        string oldName = d.Name;
        d.Profile.DisplayName = name;
        string newFolder = ImageStore.FolderFor(d.Profile);
        try
        {
            if (string.IsNullOrWhiteSpace(d.Profile.ImageFolder) && Directory.Exists(oldFolder) && !Directory.Exists(newFolder))
                Directory.Move(oldFolder, newFolder);
        }
        catch (Exception ex) { Log.Event("Couldn't move images folder: " + ex.Message); }
        ImageStore.Reload();
        ImageStore.EnsureFolder(d.Profile);
        _s.Save();
        Log.Event($"Renamed \"{oldName}\" to \"{name}\".");
        UpdateUi();
        RefreshFlyout();
    }

    void IAppHost.ForgetDevice(DeviceState d) => ForgetDevice(d);
    public void OpenImages(DeviceState d) => OpenImagesFolder(d);
    public void Calibrate() => ShowCalibration();
    void IAppHost.ShowLog() => ShowLog();

    public Updater Updates => _updater;
    public Task<string> DiagnosticsAsync() => Diagnostics.BuildAsync(_s, _devices, _endpoints, _updater);
    public void Notify(string text) => Balloon("PodBridge", text);
    public void Quit() => ExitThread();

    public void Restart()
    {
        _s.Save();
        Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true });
        ExitThread();
    }

    static string StatusText(DeviceState d) =>
        d.Profile.EndpointName == null ? "connect once to finish setup"
        : !d.EndpointFound ? "not paired with this PC"
        : d.Connected ? "connected" : "not connected";

    string HotkeyLetter()
    {
        char c = string.IsNullOrEmpty(_s.HotkeyLetter) ? 'A' : char.ToUpperInvariant(_s.HotkeyLetter[0]);
        return c is >= 'A' and <= 'Z' ? c.ToString() : "A";
    }

    void ApplyHotkey()
    {
        _hotkey?.Dispose();
        _hotkey = null;
        if (!_s.Hotkey) return;
        var hk = new HotkeyWindow(HotkeyWindow.MOD_CONTROL | HotkeyWindow.MOD_ALT | HotkeyWindow.MOD_NOREPEAT, HotkeyLetter()[0]);
        if (!hk.Registered)
        {
            Log.Event($"Ctrl+Alt+{HotkeyLetter()} is already used by another app. Pick another letter in Settings › General.");
            Balloon("Keyboard shortcut unavailable",
                $"Another app already uses Ctrl+Alt+{HotkeyLetter()}. Choose a different letter in PodBridge Settings › General.",
                () => OpenSettings(0), 8000, ToolTipIcon.Warning);
            hk.Dispose();
            return;
        }
        hk.Pressed += () => ToggleConnection(null);
        _hotkey = hk;
    }

    void UpdateUi()
    {
        var connected = _devices.FirstOrDefault(d => d.Connected);
        Icon icon = connected == null ? _iconIdle
            : BatteryIcon(connected) ?? ImageStore.For(connected.Profile).Tray ?? _iconConnected;
        if (!ReferenceEquals(_tray.Icon, icon)) _tray.Icon = icon;
        if (_staleBatteryIcon != null && !ReferenceEquals(_tray.Icon, _staleBatteryIcon)) { _staleBatteryIcon.Dispose(); _staleBatteryIcon = null; }

        var lines = _devices.Select(d =>
        {
            string b = d.Battery(TimeSpan.FromMinutes(2));
            return $"{d.Name}: {StatusText(d)}" + (b.Length > 0 ? $"\n{b}" : "");
        }).ToList();
        string tip = lines.Count > 0 ? string.Join("\n", lines) : "PodBridge: no AirPods set up";
        _tray.Text = tip.Length > 127 ? tip[..127] : tip;

        // Keep the tray menu current. Windows positions it using its size *before* the Opening event,
        // so a menu last built with a long label ("not paired with this PC" at startup) used to open
        // far to the left of the cursor the first time.
        if (!_menu.Visible) BuildMenu();
    }

    Icon? _batteryIcon, _staleBatteryIcon;
    string? _batteryKey;

    /// <summary>The connected pair's tray icon with its battery level drawn on, or null to show the plain icon.</summary>
    Icon? BatteryIcon(DeviceState d)
    {
        string style = _s.TrayBatteryLook;
        if (!_s.TrayBattery || TrayBattery.Level(d.SeenWithin(TimeSpan.FromMinutes(5)) ? d.Last : null) is not var (pct, charging))
            return null;
        var imgs = ImageStore.For(d.Profile);
        int size = Math.Max(16, SystemInformation.SmallIconSize.Width);
        string key = $"{style}|{pct}|{charging}|{_s.LowBatteryPercent}|{size}|{Theme.TaskbarDark}|{imgs.GetHashCode()}|{imgs.TrayPreview?.GetHashCode()}";
        if (key == _batteryKey && _batteryIcon != null) return _batteryIcon;
        try
        {
            using var glyph = imgs.TrayPreview == null ? TrayIcons.Glyph(true, 64) : null;
            using var bmp = TrayBattery.Render(imgs.TrayPreview ?? glyph!, size, style, pct, charging, _s.LowBatteryPercent);
            _staleBatteryIcon ??= _batteryIcon;
            _batteryIcon = TrayIcons.OwnedIcon(bmp);
            _batteryKey = key;
            return _batteryIcon;
        }
        catch (Exception ex)
        {
            Log.Event("Couldn't draw the battery on the tray icon: " + ex.Message);
            return null;
        }
    }

    void RefreshFlyout() => _flyout.RefreshIfVisible(_devices, _busy);

    void ToggleFlyout()
    {
        if (_flyout.Visible) { _flyout.HideFlyout(); return; }
        // Clicking the tray icon deactivates (hides) the flyout first; don't immediately reopen it.
        if (DateTime.Now - _flyout.LastHidden < TimeSpan.FromMilliseconds(400)) return;
        _flyout.ShowFor(_devices, _busy);
    }

    void ShowLog()
    {
        if (_logForm == null || _logForm.IsDisposed)
        {
            _logForm = new LogForm();
            _logForm.Show();
        }
        else
        {
            if (_logForm.WindowState == FormWindowState.Minimized) _logForm.WindowState = FormWindowState.Normal;
            _logForm.Activate();
        }
    }

    void ShowCalibration()
    {
        if (_calibration != null && !_calibration.IsDisposed) { _calibration.Activate(); return; }
        if (_devices.Count == 0)
        {
            Balloon("PodBridge", "Set up a pair first: connect your AirPods to this PC once.", ms: 5000);
            return;
        }
        _calibration = new CalibrationForm(_s.PopupMinRssi);
        _calibration.Saved += (median, threshold) =>
        {
            _s.CalibratedDeskRssi = median;
            _s.PopupMinRssi = threshold;
            _s.Save();
            Log.Event($"Calibrated: desk signal {median} dBm, popup threshold now {threshold} dBm.");
        };
        _calibration.Show();
    }

    void OpenImagesFolder() => OpenImagesFolder(_devices.FirstOrDefault(d => d.Connected) ?? _devices.FirstOrDefault());

    void OpenImagesFolder(DeviceState? d)
    {
        if (d == null) { Directory.CreateDirectory(ImageStore.Root); Shell.Open(ImageStore.Root); return; }
        ImageStore.EnsureFolder(d.Profile);
        Shell.Open(ImageStore.FolderFor(d.Profile));
    }

    void ForgetDevice(DeviceState d)
    {
        _s.Devices.Remove(d.Profile);
        _devices.Remove(d);
        if (d.Profile.EndpointName != null) _forgotten.Add(d.Profile.EndpointName);
        _s.Save();
        Log.Event($"Forgot \"{d.Name}\". It will be added again the next time it's connected to this PC.");
        UpdateUi();
        RefreshFlyout();
    }

    // ---- Popup -------------------------------------------------------------------------

    void ShowPopup(DeviceState d, PopupMode mode, string subtitle, int autoCloseMs,
                   string? primary = null, bool animate = false, bool warning = false)
    {
        _popupMode = mode;
        _popupDevice = d;
        var imgs = ImageStore.For(d.Profile);
        bool fresh = d.SeenWithin(TimeSpan.FromSeconds(90));
        // Case opened nearby (buds not in your ears) → open case; otherwise → earbuds.
        bool caseOpen = fresh && d.Last != null && d.Last.InEarCount == 0;
        var pose = caseOpen ? Pose.OpenCase : Pose.Buds;
        Image? still = caseOpen ? imgs.CaseOpen : imgs.Buds;
        _popup.Present(new PopupContent(d.Name, subtitle, fresh ? d.Last : null, primary, autoCloseMs,
            still, pose, imgs.OpenFrames, animate, _s.AnimationFps, warning));
    }

    void OnPopupPrimary()
    {
        var d = _popupDevice;
        if (d == null) return;
        if (_popupMode == PopupMode.Offer) _ = ConnectAsync(d, "you clicked Connect");
        else if (_popupMode == PopupMode.LowBattery && _popupBackup != null) { var b = _popupBackup; _popupBackup = null; _ = SwitchPairsAsync(d, b, "low-battery card", snoozeMinutes: 30); }
        else if (d.Connected) _ = DisconnectAsync(d, auto: false);
    }

    void OnPopupDismissed(bool byUser)
    {
        if (_popupMode == PopupMode.Offer && _popupDevice != null)
        {
            var d = _popupDevice;
            int minutes;
            if (byUser)
            {
                minutes = _s.SnoozeMinutes;
                d.IgnoredOffers = 0;
            }
            else
            {
                // Ignored: back off 3 → 10 → 30 min so it doesn't keep nagging (e.g. you're on a call on your phone).
                d.IgnoredOffers++;
                minutes = d.IgnoredOffers switch { 1 => 3, 2 => 10, _ => 30 };
            }
            d.SnoozeUntil = DateTime.Now + TimeSpan.FromMinutes(minutes);
            Log.Event(byUser ? $"Offer for {d.Name} dismissed; quiet for {minutes} min."
                             : $"Offer for {d.Name} timed out; quiet for {minutes} min.");
        }
        _popupMode = PopupMode.None;
    }

    // ---- Connection --------------------------------------------------------------------

    void OnTick()
    {
        RefreshEndpoints();

        var st = _scanner.Status;
        if (_scanner.WantsRunning
            && (st == BluetoothLEAdvertisementWatcherStatus.Stopped || st == BluetoothLEAdvertisementWatcherStatus.Aborted)
            && DateTime.Now - _lastScannerRestart > TimeSpan.FromSeconds(15))
        {
            _lastScannerRestart = DateTime.Now;
            _scanner.Start();
        }

        // "Back in the case" → release the AirPods so the iPhone can take them.
        foreach (var d in _devices)
        {
            if (!_s.AutoDisconnectInCase || !d.Connected || _busy || d.InCaseSince is not DateTime since) continue;
            if (DateTime.Now - since < TimeSpan.FromSeconds(Math.Max(3, _s.AutoDisconnectSeconds))) continue;
            d.InCaseSince = null;
            Log.Event($"{d.Name} back in the case for {_s.AutoDisconnectSeconds}s; releasing them.");
            _ = DisconnectAsync(d, auto: true);
        }

        var now = DateTime.Now;
        foreach (var k in _recent.Where(kv => now - kv.Value.Time > TimeSpan.FromSeconds(5)).Select(kv => kv.Key).ToList())
            _recent.Remove(k);
        foreach (var k in _lastLogged.Where(kv => now - kv.Value.time > TimeSpan.FromMinutes(1)).Select(kv => kv.Key).ToList())
            _lastLogged.Remove(k);

        UpdateUi();
        RefreshFlyout();
    }

    void RefreshEndpoints()
    {
        try
        {
            _endpoints = BluetoothAudio.List(_s.EndpointNameMatch);
            _audioErrorLogged = false;
        }
        catch (Exception ex)
        {
            if (!_audioErrorLogged) Log.Event("Couldn't read sound devices: " + ex.Message);
            _audioErrorLogged = true;
            return;
        }
        LinkAppleEndpoints();

        foreach (var d in _devices)
        {
            bool was = d.Connected;
            var mine = _endpoints.Where(e => BluetoothAudio.SameName(e.DeviceName, d.Profile.EndpointName)).ToList();
            d.EndpointFound = mine.Count > 0;
            d.Connected = mine.Any(e => e.Flow == BluetoothAudio.ERender && e.Active);
            if (was != d.Connected) OnConnectionChanged(d);
        }
    }

    readonly HashSet<string> _sameModelWarned = new(StringComparer.OrdinalIgnoreCase);
    // Pairs forgotten in Settings aren't re-added until they've disconnected and connected again.
    readonly HashSet<string> _forgotten = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Windows tags AirPods with Apple's vendor ID and their model, so pairs are matched by model
    /// whatever they're called: a renamed pair is re-linked, and a newly connected pair is set up
    /// straight away, without waiting for its Bluetooth broadcast.
    /// </summary>
    void LinkAppleEndpoints()
    {
        bool Present(string? name) => name != null && _endpoints.Any(e => BluetoothAudio.SameName(e.DeviceName, name));
        bool Claimed(string name) => _devices.Any(d => BluetoothAudio.SameName(d.Profile.EndpointName, name));

        var apple = _endpoints.Where(e => e.Flow == BluetoothAudio.ERender && e.AppleModel != null)
            .GroupBy(e => e.DeviceName, StringComparer.OrdinalIgnoreCase)
            .Select(g => (name: g.Key, model: g.First().AppleModel!, active: g.Any(e => e.Active)));

        bool changed = false;
        foreach (var (name, model, active) in apple)
        {
            if (!active) _forgotten.Remove(name);
            if (Claimed(name) || _forgotten.Contains(name)) continue;
            var sameModel = _devices.Where(d => string.Equals(d.Profile.ModelHex, model, StringComparison.OrdinalIgnoreCase)).ToList();
            var stale = sameModel.Where(d => !Present(d.Profile.EndpointName)).ToList();
            if (stale.Count == 1)
            {
                var d = stale[0];
                Log.Event(d.Profile.EndpointName == null
                    ? $"Linked \"{d.Name}\" to Windows name \"{name}\"."
                    : $"\"{d.Name}\" is now called \"{name}\" in Windows (was \"{d.Profile.EndpointName}\"); updated.");
                d.Profile.EndpointName = name;
                changed = true;
            }
            else if (sameModel.Count == 0 && active)
            {
                AddPair(model, name, "found by its Apple model ID");
                changed = true;
            }
            else if (sameModel.Count > 0 && stale.Count == 0 && _sameModelWarned.Add(name))
            {
                Log.Event($"\"{name}\" is the same model as \"{sameModel[0].Name}\". PodBridge can only tell one pair of each model apart, so it isn't added.");
            }
        }
        if (!changed) return;
        _s.Save();
        _endpoints = BluetoothAudio.List(_s.EndpointNameMatch);
    }

    /// <summary>Saves a new pair and shows the "Set up" card.</summary>
    DeviceState AddPair(string model, string endpoint, string how)
    {
        var p = new DeviceProfile
        {
            DisplayName = ProximityMessage.KnownName(model) ?? endpoint,
            ModelHex = model,
            EndpointName = endpoint,
        };
        _s.Devices.Add(p);
        var d = new DeviceState(p);
        _devices.Add(d);
        _s.Save();
        ImageStore.EnsureFolder(p);
        Log.Event($"Set up \"{d.Name}\": model {model}, Windows name \"{endpoint}\" ({how}). You can rename it in Settings › Devices.");
        ShowPopup(d, PopupMode.Info, "Set up and ready to use", 5000);
        UpdateUi();
        RefreshFlyout();
        return d;
    }

    Action? _balloonClick;   // what clicking the notification on screen does
    string? _outputBefore;   // the playback device that was the default before PodBridge switched to AirPods

    /// <summary>
    /// Windows doesn't always move playback to AirPods when they connect. Give it a moment to do so itself,
    /// then make them the default output, remembering what was playing before.
    /// </summary>
    async void SwitchOutputTo(DeviceState d)
    {
        if (!_s.SwitchOutput) return;
        await Task.Delay(1500);
        if (!d.Connected) return;
        var target = _endpoints.FirstOrDefault(e => e.Flow == BluetoothAudio.ERender && e.Active && !e.HandsFree
                                                    && e.Id.Length > 0 && BluetoothAudio.SameName(e.DeviceName, d.Profile.EndpointName));
        if (target == null) return;
        string? current = BluetoothAudio.DefaultOutputId();
        if (string.Equals(current, target.Id, StringComparison.OrdinalIgnoreCase)) return;
        bool currentIsAirPods = _endpoints.Any(e => string.Equals(e.Id, current, StringComparison.OrdinalIgnoreCase));
        string? error = BluetoothAudio.SetDefaultOutput(target.Id);
        if (error != null) { Log.Event($"Couldn't switch sound to {d.Name}: {error}"); return; }
        if (!currentIsAirPods && current != null) _outputBefore = current;
        Log.Event($"Sound now plays through {d.Name}.");
    }

    /// <summary>When the last pair disconnects, go back to the device that was playing before (if Windows hasn't already).</summary>
    void RestoreOutput()
    {
        if (!_s.SwitchOutput || _outputBefore is not string before || _devices.Any(x => x.Connected)) return;
        _outputBefore = null;
        if (!BluetoothAudio.IsActiveOutput(before)) return;
        if (string.Equals(BluetoothAudio.DefaultOutputId(), before, StringComparison.OrdinalIgnoreCase)) return;
        string? error = BluetoothAudio.SetDefaultOutput(before);
        Log.Event(error == null ? "Sound switched back to the previous output." : "Couldn't switch sound back: " + error);
    }

    void OnConnectionChanged(DeviceState d)
    {
        Log.Event(d.Connected ? $"{d.Name} connected." : $"{d.Name} disconnected from this PC.");
        d.LostAt = !d.Connected && DateTime.Now > d.ExpectDisconnectUntil ? DateTime.Now : null;
        if (d.Connected) SwitchOutputTo(d);
        else RestoreOutput();
        d.ResetEar();
        if (d.Connected) d.IgnoredOffers = 0;
        if (!d.Connected && !_devices.Any(x => x.Connected)) _media.Forget();
        if (d.Connected)
        {
            CheckMicrophone(d);
            if (!_busy && _popupMode == PopupMode.Offer && _popupDevice == d && _popup.IsShowing)
                ShowPopup(d, PopupMode.Info, "Connected to this PC", 3000);
        }
        UpdateUi();
        RefreshFlyout();
    }

    /// <summary>Confirms the AirPods mic (hands-free) is disabled, so calls can't drop music to phone quality.</summary>
    void CheckMicrophone(DeviceState d)
    {
        if (d.MicChecked) return;
        d.MicChecked = true;
        var mics = _endpoints.Where(e => e.Flow == BluetoothAudio.ECapture && BluetoothAudio.SameName(e.DeviceName, d.Profile.EndpointName)).ToList();
        var enabled = mics.Where(e => e.State != BluetoothAudio.StateDisabled).ToList();
        if (mics.Count == 0)
            Log.Event($"Mic check, {d.Name}: no AirPods microphone device found. Hands-free is fully off. ✓");
        else if (enabled.Count == 0)
            Log.Event($"Mic check, {d.Name}: AirPods microphone is disabled. ✓");
        else
            Log.Event($"Mic check, {d.Name}: the AirPods microphone is still enabled ({string.Join(", ", enabled.Select(e => e.Name))}). " +
                      "Disable it in Sound settings › More sound settings › Recording, or turn off 'Handsfree Telephony' for this pair in Control Panel › Devices and Printers › Properties › Services.");
    }

    DeviceState? DefaultTarget() =>
        _devices.FirstOrDefault(d => d.Connected)
        ?? _devices.Where(d => d.Profile.EndpointName != null).OrderByDescending(d => d.LastTime).FirstOrDefault();

    void ToggleConnection(DeviceState? d)
    {
        d ??= DefaultTarget();
        if (d == null || _busy) return;
        if (d.Connected) _ = DisconnectAsync(d, auto: false);
        else if (_devices.FirstOrDefault(x => x.Connected) is { } other) _ = SwitchPairsAsync(other, d, "you switched pairs", snoozeMinutes: _s.SnoozeMinutes);
        else _ = ConnectAsync(d, "menu / hotkey");
    }

    async Task ConnectAsync(DeviceState d, string reason)
    {
        if (_busy) return;
        if (d.Profile.EndpointName is not string endpoint)
        {
            ShowPopup(d, PopupMode.Info, "Connect this pair once from Windows Bluetooth settings so PodBridge can finish setting it up.", 8000);
            return;
        }
        _busy = true;
        UpdateUi();
        RefreshFlyout();
        try
        {
            ShowPopup(d, PopupMode.Info, "Connecting…", 0);
            Log.Event($"Connecting {d.Name} ({reason})…");
            var (ok, detail) = await Task.Run(() => BluetoothAudio.Send(endpoint, connect: true));
            Log.Event(detail);
            if (!ok)
            {
                ShowPopup(d, PopupMode.Info, "Couldn't connect. " + detail, 9000);
                return;
            }
            for (int i = 0; i < 20 && !d.Connected; i++)
            {
                await Task.Delay(500);
                RefreshEndpoints();
            }
            ShowPopup(d, PopupMode.Info, d.Connected ? "Connected to this PC" : "Asked Windows to connect; it hasn't confirmed yet.", d.Connected ? 3000 : 6000);
        }
        catch (Exception ex)
        {
            Log.Event("Connect failed: " + ex.Message);
            ShowPopup(d, PopupMode.Info, "Couldn't connect: " + ex.Message, 8000);
        }
        finally
        {
            _busy = false;
            UpdateUi();
            RefreshFlyout();
        }
    }

    async Task DisconnectAsync(DeviceState d, bool auto)
    {
        if (_busy || d.Profile.EndpointName is not string endpoint) return;
        _busy = true;
        UpdateUi();
        RefreshFlyout();
        try
        {
            Log.Event($"Disconnecting {d.Name}{(auto ? " (back in case)" : "")}…");
        d.ExpectDisconnect();
            var (ok, detail) = await Task.Run(() => BluetoothAudio.Send(endpoint, connect: false));
            Log.Event(detail);
            // After an automatic release the case is usually still open on the desk: don't offer to reconnect right away.
            d.SnoozeUntil = DateTime.Now + (auto ? TimeSpan.FromMinutes(2) : TimeSpan.FromMinutes(_s.SnoozeMinutes));
            for (int i = 0; i < 10 && d.Connected; i++)
            {
                await Task.Delay(500);
                RefreshEndpoints();
            }
            string msg = !ok ? "Couldn't disconnect. " + detail
                : auto ? "Back in the case, released for your iPhone"
                : d.Connected ? "Asked Windows to disconnect." : "Disconnected from this PC";
            ShowPopup(d, PopupMode.Info, msg, 3500);
        }
        catch (Exception ex)
        {
            Log.Event("Disconnect failed: " + ex.Message);
        }
        finally
        {
            _busy = false;
            UpdateUi();
            RefreshFlyout();
        }
    }

    // ---- Advertisements ----------------------------------------------------------------

    DeviceState? DeviceForModel(string modelHex) =>
        _devices.FirstOrDefault(d => string.Equals(d.Profile.ModelHex, modelHex, StringComparison.OrdinalIgnoreCase));

    void OnSighting(Sighting s)
    {
        var m = s.Msg;
        _recent[s.Address] = s;
        if (s.Rssi >= _s.LearnMinRssi) TryLearn(s);

        var d = DeviceForModel(m.ModelHex);
        LogSighting(s, d);
        if (d == null || s.Rssi < _s.TrackMinRssi) return;
        _calibration?.OnSighting(s);

        // If several of the same model are around, only react to the closest one.
        var best = _recent.Values
            .Where(x => x.Msg.ModelHex == m.ModelHex && s.Time - x.Time < TimeSpan.FromSeconds(4))
            .MaxBy(x => x.Rssi);
        if (best == null || best.Address != s.Address) return;

        d.AddRssi(s.Time, s.Rssi);
        var gap = s.Time - d.LastSeen;
        d.LastSeen = s.Time;
        d.Last = m;
        d.LastTime = s.Time;
        BatteryHistory.For(d.Profile)?.Add(new BatterySample(s.Time, m.Left, m.Right, m.Case, m.LeftCharging, m.RightCharging, m.CaseCharging));
        bool caseJustOpened = gap > TimeSpan.FromSeconds(30) && m.InEarCount == 0;

        if (d.Connected)
        {
            if (caseJustOpened && _s.BatteryPopupOnCaseOpen && !_popup.IsShowing && !_busy)
                ShowPopup(d, PopupMode.Info, "Connected to this PC", 6000, "Disconnect", animate: true);
            HandleEarDetection(d, m);
            HandleInCase(d, m);
            HandleLowBattery(d, m);
        }
        else if (DeviceState.LooksMovedAway(d.LostAt, s.Time, m.InEarCount, d.SmoothedRssi, _s.PopupMinRssi - 10))
        {
            d.LostAt = null;
            Log.Event($"{d.Name} left this PC and are still in your ears nearby: another device (your iPhone) took them.");
            if (_s.MovedAwayCard && !_busy && !AwayFromPc("Moved to your iPhone"))
                ShowPopup(d, PopupMode.Offer, "Moved to your iPhone", 12000, "Bring Back");
        }
        else
        {
            if (d.LostAt is DateTime lost && s.Time - lost > TimeSpan.FromSeconds(30)) d.LostAt = null;
            MaybeOffer(d, s, caseJustOpened);
        }
    }

    /// <summary>
    /// Adds a new pair (or finishes setting up a migrated one) while exactly one AirPods device is
    /// connected to Windows that PodBridge doesn't know yet. To avoid grabbing the wrong broadcast,
    /// a model must be the strongest unclaimed one nearby, at least 6 dB ahead of any other model,
    /// four times within 20 seconds.
    /// </summary>
    void TryLearn(Sighting s)
    {
        var claimed = _devices.Where(d => d.Profile.EndpointName != null).Select(d => d.Profile.EndpointName!).ToList();
        var unclaimed = _endpoints
            .Where(e => e.Flow == BluetoothAudio.ERender && e.Active && e.AppleModel == null
                        && !claimed.Any(c => BluetoothAudio.SameName(c, e.DeviceName)))
            .Select(e => e.DeviceName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (unclaimed.Count != 1) { ResetLearning(null); return; }

        string endpoint = unclaimed[0];
        if (!string.Equals(endpoint, _learnEndpoint, StringComparison.OrdinalIgnoreCase)
            || DateTime.Now - _learnStarted > TimeSpan.FromSeconds(20))
            ResetLearning(endpoint);

        bool ModelClaimed(string model) => DeviceForModel(model)?.Profile.EndpointName != null;
        if (ModelClaimed(s.Msg.ModelHex)) return;

        var ranking = _recent.Values
            .Where(x => s.Time - x.Time < TimeSpan.FromSeconds(3) && x.Rssi >= _s.LearnMinRssi && !ModelClaimed(x.Msg.ModelHex))
            .GroupBy(x => x.Msg.ModelHex, StringComparer.OrdinalIgnoreCase)
            .Select(g => (model: g.Key, rssi: g.Max(x => (int)x.Rssi)))
            .OrderByDescending(x => x.rssi)
            .ToList();
        if (ranking.Count == 0 || !string.Equals(ranking[0].model, s.Msg.ModelHex, StringComparison.OrdinalIgnoreCase)) return;
        if (ranking.Count > 1 && ranking[0].rssi - ranking[1].rssi < 6) return;

        _learnVotes[s.Msg.ModelHex] = _learnVotes.GetValueOrDefault(s.Msg.ModelHex) + 1;
        if (_learnVotes[s.Msg.ModelHex] < 4) return;
        ResetLearning(null);

        var existing = DeviceForModel(s.Msg.ModelHex);
        if (existing == null)
        {
            var p = new DeviceProfile
            {
                DisplayName = ProximityMessage.KnownName(s.Msg.ModelHex) ?? endpoint,
                ModelHex = s.Msg.ModelHex,
                EndpointName = endpoint,
            };
            _s.Devices.Add(p);
            existing = new DeviceState(p);
            _devices.Add(existing);
        }
        else
        {
            existing.Profile.EndpointName = endpoint;
        }
        _s.Save();
        ImageStore.EnsureFolder(existing.Profile);
        Log.Event($"Set up \"{existing.Name}\": model {s.Msg.ModelHex}, Windows name \"{endpoint}\" ({s.Rssi} dBm). You can rename it in Settings › Devices.");
        ShowPopup(existing, PopupMode.Info, "Set up and ready to use", 5000);
        RefreshEndpoints();
        UpdateUi();
        RefreshFlyout();
    }

    void ResetLearning(string? endpoint)
    {
        _learnVotes.Clear();
        _learnEndpoint = endpoint;
        _learnStarted = DateTime.Now;
    }

    void LogSighting(Sighting s, DeviceState? d)
    {
        var m = s.Msg;
        bool changed = !_lastLogged.TryGetValue(s.Address, out var prev) || prev.key != m.PlainKey;
        if (!changed && s.Time - prev.time < TimeSpan.FromSeconds(2)) return;
        _lastLogged[s.Address] = (s.Time, m.PlainKey);
        string who = d != null ? $"[{d.Name}]" : m.ModelName;
        Log.Adv($"{s.Address:X12}  {s.Rssi,4} dBm  {m.ModelHex} {who,-24}  status {m.Status:X2} inEar {m.InEarCount} inCase {(m.InCase ? 1 : 0)}  lid {m.Lid:X2}  {m.BatteryText()}  {(changed ? "*" : " ")} raw {Convert.ToHexString(m.Raw)}", d != null);
    }

    void MaybeOffer(DeviceState d, Sighting s, bool caseJustOpened)
    {
        if (!_s.NearbyPopup) return;
        if (!d.EndpointFound || _busy || _considering || _popup.IsShowing) return;
        if (DateTime.Now < d.SnoozeUntil) return;
        if ((d.SmoothedRssi ?? s.Rssi) < _s.PopupMinRssi || s.Rssi < _s.PopupMinRssi - 10) return;
        if (AwayFromPc($"Connect {d.Name}")) return;

        // Need 2+ strong sightings within 3 s so a stray packet can't trigger it.
        d.OfferHits.Add(s.Time);
        d.OfferHits.RemoveAll(t => s.Time - t > TimeSpan.FromSeconds(3));
        if (d.OfferHits.Count < 2) return;
        d.OfferHits.Clear();

        ConsiderOffer(d, s, caseJustOpened || s.Msg.InEarCount == 0);
    }

    /// <summary>
    /// True when you're not at the PC (locked, or no keyboard/mouse use for a couple of minutes),
    /// so cards that ask you something stay away, e.g. while you fall asleep with your AirPods in.
    /// Logs once per stretch away.
    /// </summary>
    bool AwayFromPc(string card)
    {
        if (Presence.AtPc || (_somethingPlaying && !Presence.Locked))
        {
            _awayLogged = false;
            return false;
        }
        if (!_awayLogged)
        {
            _awayLogged = true;
            Log.Event($"Not showing \"{card}\": you're away from the PC ({Presence.AwayReason()}). Cards wait until you're back.");
        }
        return true;
    }

    bool _awayLogged;
    bool _somethingPlaying;

    void ConsiderOffer(DeviceState d, Sighting s, bool animate)
    {
        if (!_s.NearbyPopup || d.Connected || _busy) return;
        Log.Event($"Offering to connect {d.Name} ({d.SmoothedRssi} dBm smoothed, {s.Msg.InEarCount} in ear).");
        ShowPopup(d, PopupMode.Offer, "Not connected to this PC", 20000, "Connect", animate);
    }

    // ---- Scanning duty cycle ---------------------------------------------------------------

    /// <summary>
    /// Constant Bluetooth LE scanning shares the radio with the AirPods' audio stream, and on many
    /// adapters that causes skips. While a pair is connected we only listen in short bursts
    /// (enough for ear detection, battery and "back in the case"); otherwise we listen all the time.
    /// </summary>
    void UpdateScanDuty()
    {
        string mode = _s.ScanWhileListening ?? "Balanced";
        bool listening = _devices.Any(d => d.Connected);
        string effective = !listening || mode.Equals("Continuous", StringComparison.OrdinalIgnoreCase) ? "Continuous" : mode;
        if (effective != _lastDutyMode)
        {
            Log.Event(effective == "Continuous"
                ? (listening ? "Scanning continuously while listening (your setting)." : "Scanning continuously (no AirPods connected).")
                : $"AirPods connected: scanning in short bursts ({effective}) to leave the radio free for audio.");
            _lastDutyMode = effective;
        }

        bool shouldRun;
        if (effective == "Continuous")
        {
            shouldRun = true;
        }
        else
        {
            double period = effective.Equals("Minimal", StringComparison.OrdinalIgnoreCase) ? 30_000 : 8_000;
            const double window = 2_500;
            double phase = (DateTime.Now - _dutyEpoch).TotalMilliseconds % period;
            shouldRun = phase < window;
        }

        if (shouldRun && !_scanner.Running)
        {
            // Don't hammer a radio that's off or busy stopping; OnTick handles longer outages.
            if (_scanner.Status != BluetoothLEAdvertisementWatcherStatus.Stopping
                && DateTime.Now - _lastDutyStart > TimeSpan.FromSeconds(1))
            {
                _lastDutyStart = DateTime.Now;
                _scanner.Start();
            }
        }
        else if (!shouldRun && _scanner.WantsRunning)
        {
            _scanner.Pause();
        }
    }

    // ---- Connect when you start playing ---------------------------------------------------

    /// <summary>
    /// Every second: which media apps are playing? An app that *starts* playing (Spotify, a
    /// YouTube tab, a media player) while your AirPods are in your ears nearby triggers the
    /// hand-off. Anything already playing, and Windows system sounds (which never appear as
    /// media sessions), are ignored.
    /// </summary>
    async void PollMedia()
    {
        if (_mediaPolling) return;
        _mediaPolling = true;
        try
        {
            var now = await _media.PlayingAppsAsync();
            _somethingPlaying = now.Count > 0; // watching a video counts as being at the PC
            if (_s.WhenPlayingMode == "Off") { _playingBefore = null; return; }
            var before = _playingBefore;
            _playingBefore = now;
            if (before == null) return; // first look: just remember what's already playing
            var started = now.FirstOrDefault(id => !before.Contains(id));
            if (started != null) await OnPlaybackStarted(started);
        }
        catch (Exception ex)
        {
            Log.Event("Media check failed: " + ex.Message);
        }
        finally
        {
            _mediaPolling = false;
        }
    }

    async Task OnPlaybackStarted(string appId)
    {
        if (_busy || _devices.Any(x => x.Connected)) return;
        if (DateTime.Now - _lastAutoConnect < TimeSpan.FromSeconds(30)) return;

        if (_s.WhenPlayingMode == "Ask")
        {
            // Offer whichever pair is nearby: in your ears first, then the strongest signal.
            var near = _devices
                .Where(x => x.Profile.EndpointName != null && x.EndpointFound && x.SeenWithin(TimeSpan.FromSeconds(60))
                            && DateTime.Now >= x.SnoozeUntil)
                .OrderByDescending(x => x.Last?.InEarCount ?? 0)
                .ThenByDescending(x => x.SmoothedRssi ?? -999)
                .FirstOrDefault();
            if (near == null)
            {
                Log.Event($"{appId} started playing; no AirPods nearby to offer.");
                return;
            }
            if (_popup.IsShowing) return;
            if (AwayFromPc("Playing on this PC")) return;
            if (!await PlayingHereAsync(appId) || _popup.IsShowing || _devices.Any(x => x.Connected)) return;
            _lastAutoConnect = DateTime.Now;
            Log.Event($"{appId} started playing; offering to connect {near.Name}.");
            ShowPopup(near, PopupMode.Offer, "Playing on this PC", 20000, "Connect");
            return;
        }

        var d = _devices
            .Where(x => x.Profile.EndpointName != null && x.EndpointFound
                        && x.SeenWithin(TimeSpan.FromSeconds(15)) && x.Last is { InEarCount: > 0 }
                        && (x.SmoothedRssi ?? -999) >= _s.PopupMinRssi)
            .OrderByDescending(x => x.SmoothedRssi)
            .FirstOrDefault();
        if (d == null)
        {
            Log.Event($"{appId} started playing; no AirPods in your ears nearby, so nothing to do.");
            return;
        }
        if (!await PlayingHereAsync(appId) || _busy || _devices.Any(x => x.Connected)) return;

        _lastAutoConnect = DateTime.Now;
        Log.Event($"{appId} started playing while {d.Name} are in your ears; switching them to this PC.");
        // Hold the audio for a moment so it doesn't come out of the speakers while connecting.
        bool held = await _media.PauseAppAsync(appId);
        await ConnectAsync(d, $"auto: {appId} started playing");
        if (held)
        {
            await Task.Delay(d.Connected ? 700 : 0); // let Windows switch its output to the AirPods
            await _media.PlayAppAsync(appId);
            _playingBefore?.Add(appId);
        }
    }

    /// <summary>
    /// Is the sound really coming out of this PC? Spotify reports "Playing" while it's only a
    /// remote for Spotify Connect (music on your phone), so wait briefly for the app's own audio.
    /// </summary>
    async Task<bool> PlayingHereAsync(string appId)
    {
        var (heard, why) = await AppAudio.ListenWhyAsync(appId, TimeSpan.FromSeconds(2.5));
        if (heard != AppAudio.Result.Silent)
        {
            Log.Event($"{appId} sound check: {heard} ({why}).");
            return true;
        }
        Log.Event($"{appId} says it's playing, but no sound is coming from it on this PC (probably controlling another device); ignoring.");
        return false;
    }

    void HandleEarDetection(DeviceState d, ProximityMessage m)
    {
        if (!_s.EarDetection) return;
        int now = m.InEarCount;

        // Require the same reading twice in a row before acting on it.
        if (d.PendingInEar == now) d.PendingCount++;
        else { d.PendingInEar = now; d.PendingCount = 1; }
        if (d.PendingCount < 2 || d.StableInEar == now) return;

        int? prev = d.StableInEar;
        d.StableInEar = now;
        if (prev == null) return;

        Log.Event($"{d.Name} in-ear changed: {prev} → {now}.");
        switch (EarRules.Decide(prev.Value, now, _s.PauseOnlyWhenBothOut, _media.HasPaused))
        {
            case EarAction.Pause: Pause(); break;
            case EarAction.Resume: Resume(); break;
        }
    }

    void HandleInCase(DeviceState d, ProximityMessage m)
    {
        // Only trust "in the case" when a bud also reports charging, which it does whenever it's
        // really in a case with battery; on a model that decodes differently this fails safe.
        if (m.InEarCount == 0 && m.InCase && (m.LeftCharging || m.RightCharging))
        {
            if (d.InCaseSince == null) Log.Event($"{d.Name}: buds in the case.");
            d.InCaseSince ??= DateTime.Now;
        }
        else
        {
            d.InCaseSince = null;
        }
    }

    async void Pause()
    {
        try
        {
            int n = await _media.PauseAllPlayingAsync();
            Log.Event(n > 0 ? $"Paused {n} player(s)." : "AirPod out, but nothing was playing.");
        }
        catch (Exception ex) { Log.Event("Pause failed: " + ex.Message); }
    }

    async void Resume()
    {
        try
        {
            int n = await _media.ResumeOursAsync();
            Log.Event($"Resumed {n} player(s).");
        }
        catch (Exception ex) { Log.Event("Resume failed: " + ex.Message); }
    }

    /// <summary>Connect one pair, then let go of the other (menu, flyout, or the low-battery card's button).</summary>
    async Task SwitchPairsAsync(DeviceState from, DeviceState to, string reason, int snoozeMinutes)
    {
        Log.Event($"Switching from {from.Name} to {to.Name} ({reason}).");
        await ConnectAsync(to, reason);
        if (!to.Connected || !from.Connected || from.Profile.EndpointName is not string endpoint) return;
        from.ExpectDisconnect();
        var (ok, detail) = await Task.Run(() => BluetoothAudio.Send(endpoint, connect: false));
        Log.Event($"Released {from.Name}: {detail}");
        from.SnoozeUntil = DateTime.Now + TimeSpan.FromMinutes(snoozeMinutes); // don't offer the old pair straight back
        RefreshEndpoints();
        UpdateUi();
        RefreshFlyout();
    }

    void HandleLowBattery(DeviceState d, ProximityMessage m)
    {
        if (!_s.LowBatteryAlerts) return;
        var levels = new List<int>();
        if (m.Left is int l && !m.LeftCharging) levels.Add(l);
        if (m.Right is int r && !m.RightCharging) levels.Add(r);
        if (levels.Count == 0) return;
        int min = levels.Min();
        if (!d.LowAlerted && min <= _s.LowBatteryPercent)
        {
            d.LowAlerted = true;
            Log.Event($"{d.Name} low battery: {m.BatteryText()}");
            var backup = _devices.FirstOrDefault(x => x != d && x.Profile.EndpointName != null && x.EndpointFound && !x.Connected);
            _popupBackup = backup;
            ShowPopup(d, PopupMode.LowBattery, $"Battery low · {min}% left", 12000,
                backup != null ? $"Switch to {backup.Name}" : null, warning: true);
        }
        else if (min >= _s.LowBatteryPercent + 10)
        {
            d.LowAlerted = false;
        }
    }

    // ---- Shutdown ----------------------------------------------------------------------

    protected override void ExitThreadCore()
    {
        Log.Event("PodBridge exiting.");
        _tick.Stop();
        _mediaTick.Stop();
        _dutyTick.Stop();
        _scanner.Dispose();
        _hotkey?.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        if (_logForm != null && !_logForm.IsDisposed) _logForm.Close();
        if (_calibration != null && !_calibration.IsDisposed) _calibration.Close();
        if (_settingsForm != null && !_settingsForm.IsDisposed) _settingsForm.Close();
        _flyout.Dispose();
        _popup.Dispose();
        _ui.Dispose();
        base.ExitThreadCore();
    }
}
