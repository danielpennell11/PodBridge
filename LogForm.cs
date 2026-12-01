using System.Diagnostics;
using System.Text;

namespace PodBridge;

/// <summary>Live view of what PodBridge sees and does — the main tool for experimenting.</summary>
internal sealed class LogForm : Form
{
    readonly TextBox _box;
    readonly CheckBox _showAdv, _onlyMine, _pause;

    public LogForm()
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "PodBridge — scan log";
        ClientSize = new Size(1100, 600);
        StartPosition = FormStartPosition.CenterScreen;

        _box = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            Dock = DockStyle.Fill,
            Font = new Font("Consolas", 9.5f),
            BackColor = Color.FromArgb(24, 24, 24),
            ForeColor = Color.Gainsboro,
        };

        _showAdv = new CheckBox { Text = "Show advertisements", Checked = true, AutoSize = true, Margin = new Padding(6, 8, 6, 6) };
        _onlyMine = new CheckBox { Text = "Only my AirPods model", AutoSize = true, Margin = new Padding(6, 8, 6, 6) };
        _pause = new CheckBox { Text = "Pause", AutoSize = true, Margin = new Padding(6, 8, 6, 6) };
        var copy = new Button { Text = "Copy all", AutoSize = true };
        var clear = new Button { Text = "Clear view", AutoSize = true };
        var folder = new Button { Text = "Open log folder", AutoSize = true };

        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(4) };
        bar.Controls.AddRange(new Control[] { _showAdv, _onlyMine, _pause, copy, clear, folder });

        Controls.Add(_box);
        Controls.Add(bar);
        ResumeLayout(false);
        PerformLayout();

        _showAdv.CheckedChanged += (_, _) => Reload();
        _onlyMine.CheckedChanged += (_, _) => Reload();
        _pause.CheckedChanged += (_, _) => { if (!_pause.Checked) Reload(); };
        copy.Click += (_, _) => { if (_box.TextLength > 0) Clipboard.SetText(_box.Text); };
        clear.Click += (_, _) => _box.Clear();
        folder.Click += (_, _) =>
        {
            Directory.CreateDirectory(AppSettings.Dir);
            Process.Start(new ProcessStartInfo(AppSettings.Dir) { UseShellExecute = true });
        };

        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!); } catch { }
        HandleCreated += (_, _) => Native.DarkTitleBar(Handle, true);
        Log.Added += OnAdded;
        FormClosed += (_, _) => Log.Added -= OnAdded;
        Reload();
    }

    bool Pass(LogEntry e) => e.Kind != "ADV" || (_showAdv.Checked && (!_onlyMine.Checked || e.Mine));

    void Reload()
    {
        var sb = new StringBuilder();
        foreach (var e in Log.Snapshot())
            if (Pass(e)) sb.Append(Log.Format(e)).Append("\r\n");
        _box.Text = sb.ToString();
        _box.SelectionStart = _box.TextLength;
        _box.ScrollToCaret();
    }

    void OnAdded(LogEntry e)
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke((MethodInvoker)(() => OnAdded(e))); } catch { }
            return;
        }
        if (_pause.Checked || !Pass(e)) return;
        if (_box.TextLength > 400_000) { Reload(); return; }
        _box.AppendText(Log.Format(e) + "\r\n");
    }
}
