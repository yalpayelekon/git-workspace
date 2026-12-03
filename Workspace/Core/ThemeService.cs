using System.Windows;

namespace GitWorkspace.Core;

public static class ThemeService
{
    private static string applied = "Dark";

    public static string Applied => applied;

    public static bool IsLight => string.Equals(applied, "Light", StringComparison.OrdinalIgnoreCase);

    public static void Apply(string? theme)
    {
        var name = string.Equals(theme, "Light", StringComparison.OrdinalIgnoreCase) ? "Light" : "Dark";
        if (string.Equals(applied, name, StringComparison.OrdinalIgnoreCase) &&
            Application.Current?.Resources.MergedDictionaries.Count > 0)
            return;

        var uri = new Uri($"Themes/{name}.xaml", UriKind.Relative);
        var dictionary = new ResourceDictionary { Source = uri };
        var app = Application.Current;
        if (app == null) return;
        app.Resources.MergedDictionaries.Clear();
        app.Resources.MergedDictionaries.Add(dictionary);
        applied = name;
    }

    public static void ApplyFromSettings() => Apply(AppSettings.Current.Theme);
}
