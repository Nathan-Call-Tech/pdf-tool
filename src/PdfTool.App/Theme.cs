#pragma warning disable WPF0001 // ThemeMode, which gives the standard controls and title bars their dark look, is still marked experimental.
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace PdfTool.App;

/// <summary>Dark gray by default, with a light mode. The choice is remembered on this PC.</summary>
internal static class Theme
{
    private sealed record Settings(string? Theme);

    private static readonly (string Name, string Dark, string Light)[] Palette =
    [
        ("Backdrop", "#262626", "#E4E7EC"), // around the page
        ("Panel", "#333333", "#F6F7F9"),
        ("Field", "#3F3F3F", "#FFFFFF"),
        ("Hover", "#484848", "#E8ECF3"),
        ("Line", "#505050", "#D5D9E0"),
        ("Ink", "#ECECEC", "#1D2430"),
        ("Muted", "#B4B4B4", "#5A6474"),
        ("Accent", "#7AA7FF", "#1F4FBF"),
        ("AccentSoft", "#3D4F73", "#DCE7FF"),
    ];

    internal static string SettingsPath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Nathan Call Tech", "PDF Tool", "settings.json");

    public static bool IsDark { get; private set; } = true;

    /// <summary>Uses the remembered choice. Anything unreadable means dark.</summary>
    public static void Load()
    {
        bool light = false;
        try { light = JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsPath))?.Theme == "light"; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        Apply(!light);
    }

    public static void Apply(bool dark)
    {
        IsDark = dark;
        var app = Application.Current;
        app.ThemeMode = dark ? ThemeMode.Dark : ThemeMode.Light;
        foreach (var (name, darkColor, lightColor) in Palette)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark ? darkColor : lightColor));
            brush.Freeze();
            app.Resources[name] = brush;
        }
    }

    public static void Remember()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(new Settings(IsDark ? "dark" : "light")));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // it just won't be remembered
    }
}
