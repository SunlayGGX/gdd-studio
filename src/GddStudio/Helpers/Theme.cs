using System.Windows;
using Microsoft.Win32;

namespace GddStudio.Helpers;

/// <summary>
/// Light or dark look: the Fluent controls (Application.ThemeMode) plus the app's own palette
/// (Themes/Palette.Light.xaml or Palette.Dark.xaml). "System" follows the Windows app mode, also when it changes.
/// </summary>
public static class Theme
{
    private static string _choice = "System";
    private static bool _applied;

    public static bool IsDark { get; private set; }

    /// <summary>Raised after the look changed, for views that draw with colours of their own (the editor's page).</summary>
    public static event Action? Changed;

    static Theme() => SystemEvents.UserPreferenceChanged += (_, e) =>
    {
        if (e.Category == UserPreferenceCategory.General && _choice == "System")
            Application.Current?.Dispatcher.BeginInvoke(() => Apply(_choice));
    };

    /// <param name="choice">"System", "Light" or "Dark"; anything else means "System".</param>
    public static void Apply(string? choice)
    {
        _choice = choice is "Light" or "Dark" ? choice : "System";
        var dark = _choice == "Dark" || (_choice == "System" && WindowsAppsAreDark());
        if (_applied && dark == IsDark) return;
        _applied = true;
        IsDark = dark;

        var app = Application.Current;
        app.ThemeMode = dark ? ThemeMode.Dark : ThemeMode.Light;
        var palettes = app.Resources.MergedDictionaries;
        var current = palettes.First(d => d.Source?.OriginalString.Contains("/Themes/Palette.") == true);
        palettes[palettes.IndexOf(current)] = new ResourceDictionary
        {
            Source = new Uri(dark ? "/Themes/Palette.Dark.xaml" : "/Themes/Palette.Light.xaml", UriKind.Relative),
        };
        Changed?.Invoke();
    }

    private static bool WindowsAppsAreDark() =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;
}
