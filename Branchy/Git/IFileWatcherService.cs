using Branchy.Models;

namespace Branchy.Git;

public interface IFileWatcherService : IDisposable
{
    event Action? Changed;

    void Watch(RepositoryLocation location);

    void Stop();

    void Pause();

    void Resume();
}
