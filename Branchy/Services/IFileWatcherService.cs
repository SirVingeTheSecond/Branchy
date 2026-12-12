namespace Branchy.Services;

public interface IFileWatcherService : IDisposable
{
    event Action? Changed;

    void Watch(string path);

    void Stop();

    void Pause();

    void Resume();
}
