using System.Text.Json;
using System.Text.Json.Serialization;
using Branchy.Models;

namespace Branchy.Services;

// A missing or unreadable file gives the defaults because losing preferences must not stop the app from starting.
public class JsonSettingsService : ISettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private const string UnreadableSuffix = ".bad";

    private readonly string _settingsFile;
    private readonly StoredSettings _settings;

    public JsonSettingsService(string settingsFile)
    {
        _settingsFile = settingsFile;
        _settings = Load();
    }

    public IReadOnlyList<string> GetRecentRepositories() => _settings.RecentRepositories;

    public void SetRecentRepositories(IReadOnlyList<string> paths)
    {
        if (_settings.RecentRepositories.SequenceEqual(paths))
        {
            return;
        }

        _settings.RecentRepositories = paths;
        Save();
    }

    public SavedWindowState? GetWindowState() => _settings.WindowState;

    public void SetWindowState(SavedWindowState state)
    {
        if (_settings.WindowState == state)
        {
            return;
        }

        _settings.WindowState = state;
        Save();
    }

    private StoredSettings Load()
    {
        if (!File.Exists(_settingsFile))
        {
            return new StoredSettings();
        }

        try
        {
            var json = File.ReadAllText(_settingsFile);
            return JsonSerializer.Deserialize<StoredSettings>(json, JsonOptions) ?? new StoredSettings();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Warning($"Using the default settings. {_settingsFile} could not be read: {exception.Message}");
            KeepUnreadableFile();
            return new StoredSettings();
        }
    }

    private void KeepUnreadableFile()
    {
        try
        {
            File.Move(_settingsFile, _settingsFile + UnreadableSuffix, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.Warning($"{_settingsFile} could not be kept as {UnreadableSuffix}: {exception.Message}");
        }
    }

    // A crash while writing leaves the temporary file truncated.
    // The settings file itself is replaced in one move and stays whole.
    private void Save()
    {
        var temporaryPath = _settingsFile + ".tmp";

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_settingsFile)!);
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(_settings, JsonOptions));
            File.Move(temporaryPath, _settingsFile, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.Warning($"The settings could not be saved to {_settingsFile}: {exception.Message}");
        }
    }

    private class StoredSettings : IJsonOnDeserialized
    {
        public IReadOnlyList<string> RecentRepositories { get; set; } = [];

        public SavedWindowState? WindowState { get; set; }

        // An explicit null in the file replaces the empty default.
        public void OnDeserialized() => RecentRepositories ??= [];
    }
}
