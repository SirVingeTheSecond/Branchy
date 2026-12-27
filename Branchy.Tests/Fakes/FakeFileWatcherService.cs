using Branchy.Models;
using Branchy.Services;

namespace Branchy.Tests.Fakes;

public class FakeFileWatcherService : IFileWatcherService
{
    public bool IsPaused { get; private set; }

    public event Action? Changed
    {
        add { }
        remove { }
    }

    public void Watch(RepositoryLocation location)
    {
    }

    public void Stop()
    {
    }

    public void Pause() => IsPaused = true;

    public void Resume() => IsPaused = false;

    public void Dispose()
    {
    }
}
