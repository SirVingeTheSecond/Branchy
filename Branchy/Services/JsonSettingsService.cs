using System.Text.Json;
using System.Text.Json.Serialization;
using Branchy.Models;

namespace Branchy.Services;

/// <summary>
/// Keeps the settings in memory and writes the whole file on every change.
/// A missing or unreadable file gives the defaults.
/// Losing preferences must not stop the app from starting.
/// An unreadable file is kept beside it with <see cref="UnreadableSuffix"/> before the next save replaces it.
/// </summary>
public sealed class JsonSettingsService : ISettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public const string UnreadableSuffix = ".bad";

    private readonly string _settingsFile;
    private readonly ILogService _log;
    private readonly SettingsData _data;

    public JsonSettingsService(string settingsFile, ILogService log)
    {
        _settingsFile = settingsFile;
        _log = log;
        _data = Load();
    }

    public IReadOnlyList<string> GetRecentRepositories() => _data.RecentRepositories;

    public void SetRecentRepositories(IReadOnlyList<string> paths)
    {
        if (_data.RecentRepositories.SequenceEqual(paths))
        {
            return;
        }

        _data.RecentRepositories = paths;
        Save();
    }

    public SavedWindowState? GetWindowState() => _data.WindowState;

    public void SetWindowState(SavedWindowState state)
    {
        if (_data.WindowState == state)
        {
            return;
        }

        _data.WindowState = state;
        Save();
    }

    private SettingsData Load()
    {
        if (!File.Exists(_settingsFile))
        {
            return new SettingsData();
        }

        try
        {
            var json = File.ReadAllText(_settingsFile);
            return JsonSerializer.Deserialize<SettingsData>(json, JsonOptions) ?? new SettingsData();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            _log.Warning($"Using the default settings. {_settingsFile} could not be read: {exception.Message}");
            KeepUnreadableFile();
            return new SettingsData();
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
            _log.Warning($"{_settingsFile} could not be kept as {UnreadableSuffix}: {exception.Message}");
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
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(_data, JsonOptions));
            File.Move(temporaryPath, _settingsFile, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _log.Warning($"The settings could not be saved to {_settingsFile}: {exception.Message}");
        }
    }

    private sealed class SettingsData : IJsonOnDeserialized
    {
        public IReadOnlyList<string> RecentRepositories { get; set; } = [];

        /// <summary>
        /// The one repository that settings files before <see cref="RecentRepositories"/> remember.
        /// It is read once and never written.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? LastRepositoryPath { get; set; }

        public SavedWindowState? WindowState { get; set; }

        // An explicit null in the file replaces the empty default.
        public void OnDeserialized()
        {
            RecentRepositories ??= [];
            if (LastRepositoryPath is not null && RecentRepositories.Count == 0)
            {
                RecentRepositories = [LastRepositoryPath];
            }

            LastRepositoryPath = null;
        }
    }
}
