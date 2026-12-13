using Branchy.Models;

namespace Branchy.Services;

public interface ISettingsService
{
    // Newest first.
    IReadOnlyList<string> GetRecentRepositories();

    void SetRecentRepositories(IReadOnlyList<string> paths);

    SavedWindowState? GetWindowState();

    void SetWindowState(SavedWindowState state);
}
