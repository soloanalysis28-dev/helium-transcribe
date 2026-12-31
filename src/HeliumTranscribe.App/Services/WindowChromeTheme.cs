using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using HeliumTranscribe.Core;

namespace HeliumTranscribe.App.Services;

/// <summary>
/// Makes the window frame itself follow the app theme (Halo, 2026-12-31:
/// Dark theme with a light OS title bar looked broken). The visible title
/// bar is our own themed row (WindowChrome in MainWindow.xaml); this tells
/// DWM the same story for everything Windows still draws: immersive dark
/// mode (caption/shadow/thumbnail chrome), and on Windows 11 the exact
/// border/caption/text colours taken from the active theme brushes.
/// Every call is best-effort: older Windows builds simply ignore the
/// attributes they do not know, and the custom bar carries the look.
/// </summary>
public static class WindowChromeTheme
{
    // DWMWINDOWATTRIBUTE values.
    private const int DwmwaUseImmersiveDarkMode = 20;       // Win10 20H1+ / Win11
    private const int DwmwaUseImmersiveDarkModeLegacy = 19; // Win10 1809-1909
    private const int DwmwaBorderColor = 34;                // Win11
    private const int DwmwaCaptionColor = 35;               // Win11
    private const int DwmwaTextColor = 36;                  // Win11

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd, int attribute, ref int value, int size);

    public static void Apply(Window window, ThemeChoice theme)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            // Handle not created yet (constructor): apply once it exists.
            void OnSourceInitialized(object? sender, EventArgs e)
            {
                window.SourceInitialized -= OnSourceInitialized;
                Apply(window, theme);
            }
            window.SourceInitialized += OnSourceInitialized;
            return;
        }

        var dark = theme == ThemeChoice.Dark ? 1 : 0;
        if (DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int)) != 0)
            DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkModeLegacy, ref dark, sizeof(int));

        // Windows 11: frame colours exactly from the theme. COLORREF is 0x00BBGGRR.
        if (BrushColor("LineBrush") is { } border)
        {
            var value = ColorRef(border);
            DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref value, sizeof(int));
        }
        if (BrushColor("BackgroundBrush") is { } caption)
        {
            var value = ColorRef(caption);
            DwmSetWindowAttribute(hwnd, DwmwaCaptionColor, ref value, sizeof(int));
        }
        if (BrushColor("InkBrush") is { } text)
        {
            var value = ColorRef(text);
            DwmSetWindowAttribute(hwnd, DwmwaTextColor, ref value, sizeof(int));
        }
    }

    private static Color? BrushColor(string key) =>
        Application.Current.Resources[key] is SolidColorBrush brush ? brush.Color : null;

    private static int ColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16);
}
