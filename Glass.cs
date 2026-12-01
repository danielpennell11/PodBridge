using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace PodBridge;

/// <summary>A window that paints a backdrop (frosted glass) its child controls should show through.</summary>
internal interface IBackdropHost
{
    /// <summary>Paint the backdrop in the host's client coordinates.</summary>
    void PaintBackdrop(Graphics g);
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
}

/// <summary>
/// Frosted glass: a blurred snapshot of the screen behind a window, taken just before it
/// appears, with the theme's background tinted over it.
/// </summary>
internal sealed class Glass : IDisposable
{
    /// <summary>Set from settings.</summary>
    public static bool Enabled { get; set; } = true;

    Bitmap? _blur;
    Point _origin;

    public void Capture(Rectangle screenRect)
    {
        Clear();
        if (!Enabled || screenRect.Width <= 0 || screenRect.Height <= 0) return;
        try
        {
            using var shot = new Bitmap(screenRect.Width, screenRect.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(shot))
                g.CopyFromScreen(screenRect.Location, Point.Empty, screenRect.Size);
            _blur = Blur(shot);
            _origin = screenRect.Location;
        }
        catch
        {
            _blur = null; // e.g. secure desktop; fall back to a solid background
        }
    }

    /// <summary>Downscale then upscale with smooth filtering: a fast, wide blur.</summary>
    static Bitmap Blur(Bitmap src)
    {
        using var wrap = new ImageAttributes();
        wrap.SetWrapMode(WrapMode.TileFlipXY); // avoids dark edges
        int sw = Math.Max(1, src.Width / 12), sh = Math.Max(1, src.Height / 12);
        using var small = new Bitmap(sw, sh, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(small))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            g.DrawImage(src, new Rectangle(0, 0, sw, sh), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, wrap);
        }
        var result = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(result))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(small, new Rectangle(0, 0, src.Width, src.Height), 0, 0, sw, sh, GraphicsUnit.Pixel, wrap);
        }
        return result;
    }

    /// <summary>Paints the glass for a window whose client area is at <paramref name="screenLocation"/>.</summary>
    public void Paint(Graphics g, Point screenLocation, Size clientSize)
    {
        var t = Theme.Current;
        if (_blur == null)
        {
            g.Clear(t.Window);
            return;
        }
        g.Clear(t.Window); // anything the snapshot doesn't cover
        g.DrawImage(_blur, new Rectangle(_origin.X - screenLocation.X, _origin.Y - screenLocation.Y, _blur.Width, _blur.Height));
        using var tint = new SolidBrush(Color.FromArgb(t.Dark ? 200 : 196, t.Window));
        g.FillRectangle(tint, new Rectangle(Point.Empty, clientSize));
        // Faint top highlight, like light catching the glass.
        using var sheen = new LinearGradientBrush(new Rectangle(0, 0, Math.Max(1, clientSize.Width), Math.Max(2, clientSize.Height / 3)),
            Color.FromArgb(t.Dark ? 14 : 30, Color.White), Color.FromArgb(0, Color.White), LinearGradientMode.Vertical);
        g.FillRectangle(sheen, new Rectangle(0, 0, clientSize.Width, Math.Max(2, clientSize.Height / 3)));
    }

    public void Clear()
    {
        _blur?.Dispose();
        _blur = null;
    }

    public void Dispose() => Clear();
}
