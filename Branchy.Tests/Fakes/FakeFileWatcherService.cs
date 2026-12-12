using Branchy.Services;

namespace Branchy.Tests.Fakes;

public class FakeFileWatcherService : IFileWatcherService
{
    public event Action? Changed
    {
        add { }
        remove { }
    }

    public string? WatchedPath { get; private set; }

    public void Watch(string path) => WatchedPath = path;

    public void Stop() => WatchedPath = null;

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
