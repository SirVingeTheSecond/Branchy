namespace Branchy.Services;

/// <summary>
/// Raises <see cref="Changed"/> once a burst of file changes in the watched folder has been quiet for <see cref="DebounceDelay"/>.
/// It raises the event on the synchronization context that created it.
/// In the app that is the UI thread.
/// </summary>
public sealed class FileWatcherService : IFileWatcherService
{
    internal static readonly TimeSpan DebounceDelay = TimeSpan.FromMilliseconds(300);

    // Inside .git only these change when a commit, checkout, fetch or stage happens in a terminal.
    // Objects, logs and lock files change with them and add nothing.
    private static readonly string[] WatchedGitEntries = ["HEAD", "index", "packed-refs", "refs"];
    private const string GitFolder = ".git";
    private const string LockFileExtension = ".lock";

    private readonly Lock _lock = new();
    private readonly SynchronizationContext? _creatorContext = SynchronizationContext.Current;

    private FileSystemWatcher? _watcher;
    private Timer? _debounceTimer;
    private bool _isDisposed;
    private bool _paused;

    public event Action? Changed;

    public void Watch(string path)
    {
        if (!Directory.Exists(path))
        {
            throw new ArgumentException($"The folder to watch does not exist: {path}", nameof(path));
        }

        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            StopWatching();

            _debounceTimer = new Timer(_ => OnQuiet());
            _watcher = new FileSystemWatcher(path)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                IncludeSubdirectories = true
            };
            _watcher.Changed += OnFileSystemEvent;
            _watcher.Created += OnFileSystemEvent;
            _watcher.Deleted += OnFileSystemEvent;
            _watcher.Renamed += OnFileSystemEvent;

            // The watcher loses events when its buffer overflows.
            // A refresh then reads whatever changed.
            _watcher.Error += (_, _) => RestartDebounce();
            _watcher.EnableRaisingEvents = true;
        }
    }

    public void Stop()
    {
        lock (_lock)
        {
            StopWatching();
        }
    }

    public void Pause()
    {
        lock (_lock)
        {
            _paused = true;
        }
    }

    public void Resume()
    {
        lock (_lock)
        {
            _paused = false;
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _isDisposed = true;
            StopWatching();
        }
    }

    private void OnFileSystemEvent(object sender, FileSystemEventArgs args)
    {
        var watchedFolder = ((FileSystemWatcher)sender).Path;
        if (!IsIgnored(Path.GetRelativePath(watchedFolder, args.FullPath)))
        {
            RestartDebounce();
        }
    }

    // FileSystemWatcher raises its events on thread pool threads.
    // The timer is therefore reached under the lock.
    private void RestartDebounce()
    {
        lock (_lock)
        {
            if (!_paused)
            {
                _debounceTimer?.Change(DebounceDelay, Timeout.InfiniteTimeSpan);
            }
        }
    }

    // A change seen before the pause is still reported.
    // It waits until the pause ends.
    private void OnQuiet()
    {
        lock (_lock)
        {
            if (_paused)
            {
                _debounceTimer?.Change(DebounceDelay, Timeout.InfiniteTimeSpan);
                return;
            }
        }

        RaiseChanged();
    }

    private void RaiseChanged()
    {
        if (_creatorContext is null)
        {
            Changed?.Invoke();
        }
        else
        {
            _creatorContext.Post(_ => Changed?.Invoke(), null);
        }
    }

    private void StopWatching()
    {
        _watcher?.Dispose();
        _watcher = null;
        _debounceTimer?.Dispose();
        _debounceTimer = null;
        _paused = false;
    }

    private static bool IsIgnored(string relativePath)
    {
        var parts = relativePath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (parts[0] != GitFolder)
        {
            return false;
        }

        return parts.Length == 1
            || !WatchedGitEntries.Contains(parts[1])
            || relativePath.EndsWith(LockFileExtension, StringComparison.Ordinal);
    }
}
