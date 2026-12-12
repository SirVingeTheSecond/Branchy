using Branchy.Models;

namespace Branchy.Services;

public interface IFileWatcherService : IDisposable
{
    /// <summary>
    /// Raised once a burst of file changes has been quiet for the debounce delay.
    /// </summary>
    event Action? Changed;

    void Watch(RepositoryFolders folders);

    void Stop();

    /// <summary>
    /// Ignores every change until <see cref="Resume"/>.
    /// A change seen before the pause is reported after it.
    /// </summary>
    void Pause();

    void Resume();
}
