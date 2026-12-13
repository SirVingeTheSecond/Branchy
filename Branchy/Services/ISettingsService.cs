using Branchy.Models;

namespace Branchy.Services;

public interface ISettingsService
{
    /// <summary>
    /// The roots of the repositories opened last, newest first.
    /// </summary>
    IReadOnlyList<string> GetRecentRepositories();

    void SetRecentRepositories(IReadOnlyList<string> paths);

    SavedWindowState? GetWindowState();

    void SetWindowState(SavedWindowState state);
}
