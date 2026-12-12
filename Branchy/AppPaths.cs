namespace Branchy;

public static class AppPaths
{
    private static string AppData { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Branchy");

    public static string LogsFolder { get; } = Path.Combine(AppData, "logs");

    public static string SettingsFile { get; } = Path.Combine(AppData, "settings.json");
}
