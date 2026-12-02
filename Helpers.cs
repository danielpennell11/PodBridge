using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace PodBridge;

/// <summary>Global hotkey (default Ctrl+Alt+A) to toggle the connection.</summary>
internal sealed class HotkeyWindow : NativeWindow, IDisposable
{
    const int WM_HOTKEY = 0x0312;
    public const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_NOREPEAT = 0x4000;

    public event Action? Pressed;
    public bool Registered { get; }

    public HotkeyWindow(uint modifiers, uint virtualKey)
    {
        CreateHandle(new CreateParams());
        Registered = RegisterHotKey(Handle, 1, modifiers, virtualKey);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_HOTKEY) Pressed?.Invoke();
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        if (Handle != IntPtr.Zero)
        {
            UnregisterHotKey(Handle, 1);
            DestroyHandle();
        }
    }

    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}

/// <summary>Windows 11-style monochrome tray glyph: outlined when idle, filled when connected.</summary>
internal static class TrayIcons
{
    public static Icon Make(bool connected)
    {
        try { return Render(connected); }
        catch (Exception ex)
        {
            Log.Event("Couldn't draw the tray icon, using a default: " + ex.Message);
            return (Icon)SystemIcons.Application.Clone();
        }
    }

    static Icon Render(bool connected)
    {
        using var bmp = Glyph(connected, Math.Max(16, SystemInformation.SmallIconSize.Width));
        return OwnedIcon(bmp);
    }

    /// <summary>The generic AirPods glyph as a bitmap, in the taskbar's text colour.</summary>
    public static Bitmap Glyph(bool connected, int size)
    {
        var color = Theme.TaskbarDark ? Color.White : Color.FromArgb(28, 28, 30);
        var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            float s = size / 16f;
            float stroke = Math.Max(1f, 1.15f * s);
            Bud(g, 1.6f * s, 1.5f * s, s, mirrored: false, connected, color, stroke);
            Bud(g, 8.4f * s, 1.5f * s, s, mirrored: true, connected, color, stroke);
        }
        return bmp;
    }

    /// <summary>Icon that owns its handle, so Dispose really frees it.</summary>
    public static Icon OwnedIcon(Bitmap bmp)
    {
        IntPtr h = bmp.GetHicon();
        try
        {
            using var borrowed = Icon.FromHandle(h);
            return (Icon)borrowed.Clone();
        }
        finally
        {
            DestroyIcon(h);
        }
    }

    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr hIcon);

    static void Bud(Graphics g, float x, float y, float s, bool mirrored, bool filled, Color color, float stroke)
    {
        float head = 6f * s;
        float stemW = 2.2f * s, stemH = 8.2f * s;
        float stemX = mirrored ? x + 0.5f * s : x + head - stemW - 0.5f * s;
        using var path = new GraphicsPath { FillMode = FillMode.Winding };
        path.AddEllipse(x, y, head, head * 0.9f);
        using (var stem = Draw.Rounded(new RectangleF(stemX, y + head * 0.55f, stemW, stemH), stemW / 2))
            path.AddPath(stem, false);
        if (filled)
        {
            using var b = new SolidBrush(color);
            g.FillPath(b, path);
        }
        else
        {
            // Outline of the union: fill, then punch out a slightly smaller copy.
            using var b = new SolidBrush(color);
            g.FillPath(b, path);
            using var inner = new GraphicsPath { FillMode = FillMode.Winding };
            float k = stroke;
            float headW = head - 2 * k, headH = head * 0.9f - 2 * k;
            if (headW > 1 && headH > 1) inner.AddEllipse(x + k, y + k, headW, headH);
            // At tray sizes the stem is only ~2 px wide; leave it solid unless there's room to hollow it.
            float innerStemW = stemW - 2 * k;
            if (innerStemW > 0.8f)
            {
                using var stem = Draw.Rounded(new RectangleF(stemX + k, y + head * 0.55f, innerStemW, stemH - k), innerStemW / 2);
                inner.AddPath(stem, false);
            }
            if (inner.PointCount == 0) return;
            var old = g.CompositingMode;
            g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
            using var clear = new SolidBrush(Color.Transparent);
            g.FillPath(clear, inner);
            g.CompositingMode = old;
        }
    }
}
