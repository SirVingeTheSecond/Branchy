using Branchy.Services;

namespace Branchy.Tests.Fakes;

public sealed class FakeFileWatcherService : IFileWatcherService
{
    public event Action? Changed;

    public string? WatchedPath { get; private set; }

    public void Watch(string path) => WatchedPath = path;

    public void Stop() => WatchedPath = null;

    public void RaiseChanged() => Changed?.Invoke();

    public void Dispose()
    {
    }
}
