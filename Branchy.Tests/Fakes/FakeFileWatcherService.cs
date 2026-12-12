using Branchy.Models;
using Branchy.Services;

namespace Branchy.Tests.Fakes;

public class FakeFileWatcherService : IFileWatcherService
{
    public event Action? Changed
    {
        add { }
        remove { }
    }

    public RepositoryLocation? WatchedLocation { get; private set; }

    public void Watch(RepositoryLocation location) => WatchedLocation = location;

    public void Stop() => WatchedLocation = null;

    public void Pause()
    {
    }

    public void Resume()
    {
    }

    public void Dispose()
    {
    }
}
