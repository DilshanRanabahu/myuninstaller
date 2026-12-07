using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using MyUninstaller.Native;

namespace MyUninstaller.Services;

/// <summary>Follows the Windows app theme, or the one picked in Settings, and swaps the color dictionary.</summary>
public static class ThemeService
{
    private static ResourceDictionary? _current;

    public static bool IsDark { get; private set; }

    public static void Initialize()
    {
        Apply(WantsDark());
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category != UserPreferenceCategory.General) return;
            Application.Current.Dispatcher.BeginInvoke(Refresh);
        };
        AppSettings.Changed += Refresh;
    }

    /// <summary>Re-applies the theme when the Windows theme or the setting changed.</summary>
    public static void Refresh()
    {
        var dark = WantsDark();
        if (dark != IsDark) Apply(dark);
    }

    private static bool WantsDark() => AppSettings.Current.Theme switch
    {
        ThemeChoice.Dark => true,
        ThemeChoice.Light => false,
        _ => ReadSystemIsDark(),
    };

    private static void Apply(bool dark)
    {
        IsDark = dark;
        var dictionaries = Application.Current.Resources.MergedDictionaries;
        var next = new ResourceDictionary
        {
            Source = new Uri(dark ? "Themes/Dark.xaml" : "Themes/Light.xaml", UriKind.Relative),
        };

        if (_current is not null) dictionaries.Remove(_current);
        dictionaries.Insert(0, next);
        _current = next;

        foreach (Window window in Application.Current.Windows)
            ApplyWindowFrame(window);
    }

    /// <summary>Match the native window border and rounded corners to the theme.</summary>
    public static void ApplyWindowFrame(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        var dark = IsDark ? 1 : 0;
        NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        var corner = NativeMethods.DWMWCP_ROUND;
        NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
    }

    private static bool ReadSystemIsDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch
        {
            return true;
        }
    }
}
