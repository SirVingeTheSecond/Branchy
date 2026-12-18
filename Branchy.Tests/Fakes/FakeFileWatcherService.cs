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

    public void Watch(RepositoryFolders folders)
    {
    }

    public void Stop()
    {
    }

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
