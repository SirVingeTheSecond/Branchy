using Branchy.Models;

namespace Branchy.Services;

public interface IFileWatcherService : IDisposable
{
    event Action? Changed;

    void Watch(RepositoryLocation location);

    void Stop();

    void Pause();

    void Resume();
}
