using System.Drawing.Text;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace PodBridge;

/// <summary>Light/dark palette and typography, following the Windows app theme.</summary>
internal sealed class Theme
{
    public bool Dark { get; private init; }
    public Color Window { get; private init; }       // popup / flyout background
    public Color Grouped { get; private init; }      // settings window background
    public Color Card { get; private init; }         // rows, device cards
    public Color CardHover { get; private init; }
    public Color Text { get; private init; }
    public Color SubText { get; private init; }
    public Color Tertiary { get; private init; }
    public Color Divider { get; private init; }
    public Color Fill { get; private init; }         // secondary buttons, tracks
    public Color FillPressed { get; private init; }
    public Color Accent { get; private init; }
    public Color AccentPressed { get; private init; }
    public Color Green { get; private init; }
    public Color Red { get; private init; }
    public Color Sidebar { get; private init; }
    public Color Selection { get; private init; }

    static readonly Theme DarkTheme = new()
    {
        Dark = true,
        Window = Color.FromArgb(30, 30, 32),
        Grouped = Color.FromArgb(28, 28, 30),
        Card = Color.FromArgb(44, 44, 46),
        CardHover = Color.FromArgb(54, 54, 56),
        Text = Color.FromArgb(245, 245, 247),
        SubText = Color.FromArgb(152, 152, 157),
        Tertiary = Color.FromArgb(99, 99, 102),
        Divider = Color.FromArgb(58, 58, 60),
        Fill = Color.FromArgb(58, 58, 60),
        FillPressed = Color.FromArgb(72, 72, 74),
        Accent = Color.FromArgb(10, 132, 255),
        AccentPressed = Color.FromArgb(0, 110, 225),
        Green = Color.FromArgb(48, 209, 88),
        Red = Color.FromArgb(255, 69, 58),
        Sidebar = Color.FromArgb(36, 36, 38),
        Selection = Color.FromArgb(58, 58, 60),
    };

    static readonly Theme LightTheme = new()
    {
        Dark = false,
        Window = Color.FromArgb(250, 250, 252),
        Grouped = Color.FromArgb(242, 242, 247),
        Card = Color.White,
        CardHover = Color.FromArgb(246, 246, 248),
        Text = Color.FromArgb(29, 29, 31),
        SubText = Color.FromArgb(110, 110, 115),
        Tertiary = Color.FromArgb(174, 174, 178),
        Divider = Color.FromArgb(222, 222, 227),
        Fill = Color.FromArgb(232, 232, 237),
        FillPressed = Color.FromArgb(215, 215, 220),
        Accent = Color.FromArgb(0, 122, 255),
        AccentPressed = Color.FromArgb(0, 100, 215),
        Green = Color.FromArgb(52, 199, 89),
        Red = Color.FromArgb(255, 59, 48),
        Sidebar = Color.FromArgb(232, 232, 237),
        Selection = Color.FromArgb(214, 214, 220),
    };

    public static Theme Current { get; private set; } = Detect();
    public static event Action? Changed;

    static bool _hooked;

    public static void Hook()
    {
        if (_hooked) return;
        _hooked = true;
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category != UserPreferenceCategory.General) return;
            var t = Detect();
            if (t.Dark == Current.Dark && TaskbarDark == _lastTaskbarDark) return;
            Current = t;
            _lastTaskbarDark = TaskbarDark;
            Changed?.Invoke();
        };
    }

    static bool _lastTaskbarDark = TaskbarDark;

    /// <summary>"System" follows Windows; "Light" or "Dark" overrides it (Settings › General › Appearance).</summary>
    public static string Mode { get; private set; } = "System";

    static Theme Detect() => Mode switch
    {
        "Light" => LightTheme,
        "Dark" => DarkTheme,
        _ => ReadDword("AppsUseLightTheme", 1) == 0 ? DarkTheme : LightTheme,
    };

    public static void Apply(string? mode)
    {
        Mode = mode is "Light" or "Dark" ? mode : "System";
        var t = Detect();
        if (t.Dark == Current.Dark) return;
        Current = t;
        Changed?.Invoke();
    }

    /// <summary>The taskbar/tray can be dark while apps are light (Windows default).</summary>
    public static bool TaskbarDark => ReadDword("SystemUsesLightTheme", 0) == 0;

    static int ReadDword(string name, int fallback)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue(name) is int v ? v : fallback;
        }
        catch { return fallback; }
    }

    // ---- Typography ---------------------------------------------------------------------

    static readonly HashSet<string> Installed = LoadInstalled();
    static readonly Dictionary<(string, float, FontStyle), Font> FontCache = new();

    static HashSet<string> LoadInstalled()
    {
        try
        {
            using var fc = new InstalledFontCollection();
            return new HashSet<string>(fc.Families.Select(f => f.Name), StringComparer.OrdinalIgnoreCase);
        }
        catch { return new HashSet<string>(StringComparer.OrdinalIgnoreCase); }
    }

    static string Pick(params string[] names) => names.FirstOrDefault(Installed.Contains) ?? "Segoe UI";

    static readonly string TextFamily = Pick("Segoe UI Variable Text", "Segoe UI");
    static readonly string DisplayFamily = Pick("Segoe UI Variable Display", "Segoe UI");
    static readonly string TextSemibold = Pick("Segoe UI Variable Text Semibold", "Segoe UI Variable Text Semib", "Segoe UI Semibold");
    static readonly string DisplaySemibold = Pick("Segoe UI Variable Display Semibold", "Segoe UI Variable Display Semib", "Segoe UI Semibold");

    /// <summary>Body text.</summary>
    public static Font Body(float size = 9.75f) => Get(TextFamily, size, FontStyle.Regular);
    /// <summary>Emphasized body text.</summary>
    public static Font BodyStrong(float size = 9.75f) => Get(TextSemibold, size, FontStyle.Regular);
    /// <summary>Titles.</summary>
    public static Font Title(float size = 13f) => Get(DisplaySemibold, size, FontStyle.Regular);
    public static Font Display(float size = 13f) => Get(DisplayFamily, size, FontStyle.Regular);

    static Font Get(string family, float size, FontStyle style)
    {
        var key = (family, size, style);
        if (!FontCache.TryGetValue(key, out var f))
        {
            f = new Font(family, size, style);
            FontCache[key] = f;
        }
        return f;
    }
}

/// <summary>Windows 11 window chrome helpers (all no-ops on Windows 10).</summary>
internal static class Native
{
    const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    const int DWMWA_BORDER_COLOR = 34;

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    static void Set(IntPtr hwnd, int attr, int value)
    {
        try { DwmSetWindowAttribute(hwnd, attr, ref value, sizeof(int)); } catch { }
    }

    public static void RoundCorners(IntPtr hwnd, bool small = false) =>
        Set(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, small ? 3 : 2);

    public static void BorderColor(IntPtr hwnd, Color c) =>
        Set(hwnd, DWMWA_BORDER_COLOR, c.R | (c.G << 8) | (c.B << 16));

    public static void DarkTitleBar(IntPtr hwnd, bool dark) =>
        Set(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, dark ? 1 : 0);

    /// <summary>Rounded corners + subtle border, for borderless popups.</summary>
    public static void StylePopup(IntPtr hwnd)
    {
        RoundCorners(hwnd);
        BorderColor(hwnd, Theme.Current.Divider);
    }
}
