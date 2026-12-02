using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

using Windows.Win32;
using Windows.Win32.Foundation;

using DrawingIcon = System.Drawing.Icon;

namespace ForceBorderlessWindowed.Views;

/// <summary>Light, dark or a contrast theme: what the windows show, see App.ShownTheme.</summary>
internal enum ShownTheme
{
    Light,
    Dark,
    HighContrast,
}

/// <summary>
/// The small icon in a window's title bar: the tray glyph made for the title bar's color, instead of the app icon
/// (a dark monitor that almost disappears on the dark title bar). Only the small icon (ICON_SMALL): the taskbar
/// button and Alt+Tab keep the real app icon. In a contrast theme the artwork follows the window color of that theme.
/// </summary>
internal static class TitleBarIcon
{
    private const uint WM_SETICON = 0x0080;
    private const nuint ICON_SMALL = 0;

    // Created once per color and never destroyed: windows only borrow the handle, and the app needs at most two
    private static DrawingIcon? _forLight;
    private static DrawingIcon? _forDark;

    public static void Attach(Window window)
    {
        if (Application.Current is not App app)
        {
            return;
        }

        EventHandler onThemeChanged = (_, _) => Apply(window, app.ShownTheme);
        window.SourceInitialized += (_, _) =>
        {
            Apply(window, app.ShownTheme);
            app.ShownThemeChanged += onThemeChanged;
        };
        window.Closed += (_, _) => app.ShownThemeChanged -= onThemeChanged;
    }

    /// <summary>Light and dark follow the theme; a contrast theme by the brightness of its window color, like the tray icon.</summary>
    internal static bool IsLightBackground(ShownTheme theme, Color window) => theme switch
    {
        ShownTheme.Light => true,
        ShownTheme.Dark => false,
        _ => 0.299 * window.R + 0.587 * window.G + 0.114 * window.B > 127.5,
    };

    private static void Apply(Window window, ShownTheme theme)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == 0)
        {
            return;
        }

        var lightBackground = IsLightBackground(theme, SystemColors.WindowColor);
        nint icon = lightBackground
            ? (_forLight ??= TrayIconRenderer.CreatePlain(lightBackground: true)).Handle
            : (_forDark ??= TrayIconRenderer.CreatePlain(lightBackground: false)).Handle;
        PInvoke.SendMessage(new HWND(handle), WM_SETICON, ICON_SMALL, icon);
    }
}
