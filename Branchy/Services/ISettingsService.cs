using Branchy.Models;

namespace Branchy.Services;

public interface ISettingsService
{
    string? GetLastRepositoryPath();

    void SetLastRepositoryPath(string? path);

    SavedWindowState? GetWindowState();

    void SetWindowState(SavedWindowState state);
}
