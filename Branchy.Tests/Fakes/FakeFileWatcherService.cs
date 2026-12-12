using Branchy.Models;
using Branchy.Services;

namespace Branchy.Tests.Fakes;

public sealed class FakeFileWatcherService : IFileWatcherService
{
    public event Action? Changed;

    public RepositoryFolders? WatchedFolders { get; private set; }

    public void Watch(RepositoryFolders folders) => WatchedFolders = folders;

    public void Stop() => WatchedFolders = null;

    public bool IsPaused { get; private set; }

    public void Pause() => IsPaused = true;

    public void Resume() => IsPaused = false;

    public void RaiseChanged() => Changed?.Invoke();

    public void Dispose()
    {
    }
}
