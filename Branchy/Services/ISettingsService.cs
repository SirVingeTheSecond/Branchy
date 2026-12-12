using Branchy.Models;

namespace Branchy.Services;

public interface ISettingsService
{
    AppTheme GetTheme();

    void SetTheme(AppTheme theme);

    string? GetLastRepositoryPath();

    void SetLastRepositoryPath(string? path);

    SavedWindowState? GetWindowState();

    void SetWindowState(SavedWindowState state);
}
