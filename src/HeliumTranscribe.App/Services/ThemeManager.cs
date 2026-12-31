using System.Windows;
using HeliumTranscribe.Core;

namespace HeliumTranscribe.App.Services;

/// <summary>
/// Swaps the Light/Dark brush dictionary merged into Application.Resources.
/// Every surface references brushes via DynamicResource, so swapping the one
/// dictionary re-themes the whole window live, no restart. Dictionaries are
/// loaded once, cached, and their brushes frozen (cheaper rendering, and
/// they never change in place — the dictionary itself is what changes).
/// </summary>
public static class ThemeManager
{
    private static ResourceDictionary? _light;
    private static ResourceDictionary? _dark;

    public static void Apply(ThemeChoice theme)
    {
        var dict = theme == ThemeChoice.Dark
            ? _dark ??= Load("Themes/Dark.xaml")
            : _light ??= Load("Themes/Light.xaml");

        var merged = Application.Current.Resources.MergedDictionaries;
        if (merged.Count > 0 && ReferenceEquals(merged[0], dict)) return;
        if (merged.Count > 0) merged[0] = dict;
        else merged.Add(dict);
    }

    private static ResourceDictionary Load(string path)
    {
        var dict = new ResourceDictionary
        {
            Source = new Uri(path, UriKind.Relative)
        };
        foreach (var value in dict.Values)
            if (value is Freezable { CanFreeze: true } freezable)
                freezable.Freeze();
        return dict;
    }
}
