using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PodBridge;

/// <summary>A window that paints a backdrop (frosted glass) its child controls should show through.</summary>
internal interface IBackdropHost
{
    /// <summary>Paint the backdrop in the host's client coordinates.</summary>
    void PaintBackdrop(Graphics g);

    /// <summary>Windows is showing a live blur behind this window, so what we paint must carry real transparency.</summary>
    bool SeeThrough { get; }
}

internal static class Backdrop
{
    /// <summary>Paints whatever is behind <paramref name="c"/>: its host's glass, or its BackColor.</summary>
    public static void PaintBehind(Control c, Graphics g)
    {
        if (c.Parent is IBackdropHost host)
        {
            var state = g.Save();
            g.TranslateTransform(-c.Left, -c.Top);
            host.PaintBackdrop(g);
            g.Restore(state);
        }
        else
        {
            g.Clear(c.BackColor.A == 0 ? Theme.Current.Window : c.BackColor);
        }
    }

    public static bool SeeThrough(Control c) =>
        c is IBackdropHost self ? self.SeeThrough : c.Parent is IBackdropHost { SeeThrough: true };
}

/// <summary>
/// Frosted glass: Windows blurs whatever is behind the window, live, and we paint the theme's
/// background thinly over it. Falls back to a solid background when that isn't available.
/// </summary>
internal sealed class Glass
{
    /// <summary>Set from settings.</summary>
    public static bool Enabled { get; set; } = true;

    /// <summary>The blur is on for this window.</summary>
    public bool Live { get; private set; }

    /// <summary>Turns the blur on or off to match the settings. Call before showing the window, and when the theme changes.</summary>
    public void Apply(IntPtr hwnd)
    {
        bool want = Enabled && WindowsAllowsTransparency();
        // Our own tint does the colouring, so ask for almost none. If Windows drops the blur while the
        // window is open (e.g. battery saver), it fills with this colour instead, which still looks right.
        var tint = Color.FromArgb(1, Theme.Current.Window);
        Live = SetAccent(hwnd, want ? ACCENT_ENABLE_ACRYLICBLURBEHIND : ACCENT_DISABLED, tint) && want;
    }

    /// <summary>Paints the glass over the whole of <paramref name="g"/>, for a window of this size.</summary>
    public void Paint(Graphics g, Size clientSize)
    {
        var t = Theme.Current;
        if (!Live)
        {
            g.Clear(t.Window);
            return;
        }
        g.Clear(Color.FromArgb(t.Dark ? 200 : 196, t.Window));
        // Faint top highlight, like light catching the glass.
        var top = new Rectangle(0, 0, Math.Max(1, clientSize.Width), Math.Max(2, clientSize.Height / 3));
        using var sheen = new LinearGradientBrush(top, Color.FromArgb(t.Dark ? 14 : 30, Color.White), Color.FromArgb(0, Color.White), LinearGradientMode.Vertical);
        g.FillRectangle(sheen, top);
    }

    /// <summary>Windows replaces blur with a flat colour in these cases, so we go solid ourselves.</summary>
    static bool WindowsAllowsTransparency()
    {
        if (SystemInformation.HighContrast) return false;
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (k?.GetValue("EnableTransparency") is 0) return false;
            return Windows.System.Power.PowerManager.EnergySaverStatus != Windows.System.Power.EnergySaverStatus.On;
        }
        catch { return true; }
    }

    // The documented backdrop (DWMWA_SYSTEMBACKDROP_TYPE) goes flat on windows that don't have focus, and
    // the popup never takes focus. This older call is undocumented but keeps blurring.
    const int ACCENT_DISABLED = 0, ACCENT_ENABLE_ACRYLICBLURBEHIND = 4, WCA_ACCENT_POLICY = 19;

    [StructLayout(LayoutKind.Sequential)]
    struct ACCENT_POLICY { public int State, Flags; public uint Color; public int AnimationId; }

    [StructLayout(LayoutKind.Sequential)]
    struct COMPOSITION_DATA { public int Attribute; public IntPtr Data; public int Size; }

    [DllImport("user32.dll")]
    static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref COMPOSITION_DATA data);

    static bool SetAccent(IntPtr hwnd, int state, Color c)
    {
        var policy = new ACCENT_POLICY { State = state, Color = (uint)(c.A << 24 | c.B << 16 | c.G << 8 | c.R) };
        int size = Marshal.SizeOf<ACCENT_POLICY>();
        var mem = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(policy, mem, false);
            var data = new COMPOSITION_DATA { Attribute = WCA_ACCENT_POLICY, Data = mem, Size = size };
            return SetWindowCompositionAttribute(hwnd, ref data) != 0;
        }
        catch (EntryPointNotFoundException) { return false; }
        finally { Marshal.FreeHGlobal(mem); }
    }
}

/// <summary>
/// Painting for see-through windows. Normal window drawing loses transparency (and Windows' text drawing
/// erases it), so controls draw into a bitmap with an alpha channel, which is then copied over whole.
/// </summary>
internal static class GlassCanvas
{
    [ThreadStatic] static Graphics? _current;

    /// <summary>Is this the graphics of a see-through canvas? Text needs drawing differently there.</summary>
    public static bool Is(Graphics g) => ReferenceEquals(g, _current);

    /// <summary>Runs <paramref name="draw"/> for a control: straight to the window, or through a canvas when it's on live glass.</summary>
    public static void Paint(Control c, PaintEventArgs e, Action<Graphics> draw)
    {
        var size = c.ClientSize;
        if (!Backdrop.SeeThrough(c) || size.Width <= 0 || size.Height <= 0)
        {
            draw(e.Graphics);
            return;
        }
        using var dib = new Dib(size);
        using (var bmp = dib.AsBitmap()) DrawOn(bmp, draw);
        var hdc = e.Graphics.GetHdc();
        try { dib.CopyTo(hdc); }
        finally { e.Graphics.ReleaseHdc(hdc); }
    }

    public static void DrawOn(Bitmap bmp, Action<Graphics> draw)
    {
        using var g = Graphics.FromImage(bmp);
        var outer = _current;
        _current = g;
        try { draw(g); }
        finally { _current = outer; }
    }

    /// <summary>
    /// Same text renderer as everywhere else (so sizes and spacing match), drawn in black and white first
    /// and used as the coverage for the real colour.
    /// </summary>
    public static void Text(Graphics g, string text, Font font, Rectangle r, Color c, TextFormatFlags flags)
    {
        if (string.IsNullOrEmpty(text) || r.Width <= 0 || r.Height <= 0) return;
        // Windows draws light-on-dark and dark-on-light text at different weights: use the matching one.
        bool light = c.GetBrightness() > 0.5f;
        using var dib = new Dib(r.Size);
        using (var mg = Graphics.FromHdc(dib.Dc))
        {
            mg.Clear(light ? Color.Black : Color.White);
            TextRenderer.DrawText(mg, text, font, new Rectangle(Point.Empty, r.Size), light ? Color.White : Color.Black, flags);
        }
        dib.Recolor(px =>
        {
            int cover = ((px >> 16 & 255) + 2 * (px >> 8 & 255) + (px & 255)) / 4;
            int a = (light ? cover : 255 - cover) * c.A / 255;
            return a << 24 | (c.R * a / 255) << 16 | (c.G * a / 255) << 8 | c.B * a / 255;
        });
        using var bmp = dib.AsBitmap();
        var state = g.Save();
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(bmp, r, 0, 0, r.Width, r.Height, GraphicsUnit.Pixel);
        g.Restore(state);
    }

    /// <summary>A 32-bit bitmap that both GDI (text, copying to windows) and GDI+ (everything else) can use.</summary>
    sealed class Dib : IDisposable
    {
        readonly Size _size;
        readonly IntPtr _bitmap, _old, _bits;
        public IntPtr Dc { get; }

        public Dib(Size size)
        {
            _size = size;
            var info = new BITMAPINFOHEADER
            {
                Size = Marshal.SizeOf<BITMAPINFOHEADER>(), Width = size.Width, Height = -size.Height, // top-down
                Planes = 1, BitCount = 32,
            };
            Dc = CreateCompatibleDC(IntPtr.Zero);
            _bitmap = CreateDIBSection(Dc, ref info, 0, out _bits, IntPtr.Zero, 0);
            if (_bitmap == IntPtr.Zero)
            {
                DeleteDC(Dc);
                throw new OutOfMemoryException("Couldn't create a drawing surface.");
            }
            _old = SelectObject(Dc, _bitmap);
        }

        /// <summary>Shares this memory: dispose the bitmap first.</summary>
        public Bitmap AsBitmap() => new(_size.Width, _size.Height, _size.Width * 4, PixelFormat.Format32bppPArgb, _bits);

        public void Recolor(Func<int, int> map)
        {
            GdiFlush();
            var px = new int[_size.Width * _size.Height];
            Marshal.Copy(_bits, px, 0, px.Length);
            for (int i = 0; i < px.Length; i++) px[i] = map(px[i]);
            Marshal.Copy(px, 0, _bits, px.Length);
        }

        public void CopyTo(IntPtr hdc)
        {
            const int SRCCOPY = 0x00CC0020;
            BitBlt(hdc, 0, 0, _size.Width, _size.Height, Dc, 0, 0, SRCCOPY); // copies the alpha channel too
        }

        public void Dispose()
        {
            SelectObject(Dc, _old);
            DeleteObject(_bitmap);
            DeleteDC(Dc);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAPINFOHEADER
    {
        public int Size, Width, Height;
        public short Planes, BitCount;
        public int Compression, SizeImage, XPelsPerMeter, YPelsPerMeter, ClrUsed, ClrImportant;
    }

    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER info, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool GdiFlush();
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr hdc, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);
}
