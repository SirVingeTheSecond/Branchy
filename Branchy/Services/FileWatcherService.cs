using Branchy.Models;

namespace Branchy.Services;

/// <summary>
/// Raises <see cref="Changed"/> once a burst of file changes in a repository has been quiet for <see cref="DebounceDelay"/>.
/// It watches the working tree and the git folders that <see cref="RepositoryFolders"/> names.
/// It raises the event on the synchronization context that created it.
/// In the app that is the UI thread.
/// </summary>
public sealed class FileWatcherService : IFileWatcherService
{
    internal static readonly TimeSpan DebounceDelay = TimeSpan.FromMilliseconds(300);

    // A git command keeps the index lock for seconds at most.
    // A lock older than this was left behind by a git that crashed.
    private static readonly TimeSpan MaxIndexLockWait = TimeSpan.FromSeconds(10);

    // Inside a git folder only these change when a commit, checkout, fetch, stage or a stopped operation happens in a terminal.
    // Objects, logs and lock files change with them and add nothing.
    // A repository keeps its refs either in "refs" and "packed-refs" or in "reftable".
    // The git folder of a worktree has its own HEAD, index and operation in progress.
    // The common git folder of a linked worktree adds only the refs that every worktree shares.
    private static readonly string[] WatchedSharedEntries = ["packed-refs", "refs", "reftable"];
    private static readonly string[] WatchedWorktreeEntries = ["HEAD", "index", .. WatchedSharedEntries, .. OperationInProgressEntries.All];
    private const string GitEntry = ".git";
    private const string LockFileExtension = ".lock";
    private const string IndexLockFile = "index.lock";

    private readonly Lock _lock = new();
    private readonly SynchronizationContext? _creatorContext = SynchronizationContext.Current;
    private readonly List<FileSystemWatcher> _watchers = [];

    private string? _indexLockPath;
    private DateTime? _indexLockSeenAt;
    private Timer? _debounceTimer;
    private bool _isDisposed;
    private bool _isPaused;

    public event Action? Changed;

    /// <summary>
    /// Watches the folders of the repository.
    /// Throws when a folder does not exist.
    /// </summary>
    public void Watch(RepositoryFolders folders)
    {
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            StopWatching();

            _indexLockPath = Path.Combine(folders.GitFolder, IndexLockFile);
            _debounceTimer = new Timer(_ => OnQuiet());
            try
            {
                // In most repositories the git folder is inside the working tree.
                // The working tree watcher therefore skips it and the git folder watchers filter it.
                _watchers.Add(CreateWatcher(folders.WorkingTree, relativePath => FirstEntryOf(relativePath) != GitEntry));
                _watchers.Add(CreateWatcher(folders.GitFolder, relativePath => IsWatchedGitEntry(relativePath, WatchedWorktreeEntries)));
                if (folders.GitFolder != folders.CommonGitFolder)
                {
                    _watchers.Add(CreateWatcher(folders.CommonGitFolder, relativePath => IsWatchedGitEntry(relativePath, WatchedSharedEntries)));
                }
            }
            catch
            {
                // A watcher already created would keep running for a repository that is not open.
                StopWatching();
                throw;
            }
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
            _isPaused = true;
        }
    }

    public void Resume()
    {
        lock (_lock)
        {
            _isPaused = false;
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

    // The FileSystemWatcher constructor throws an ArgumentException that names a missing folder.
    private FileSystemWatcher CreateWatcher(string folder, Func<string, bool> isRelevant)
    {
        var watcher = new FileSystemWatcher(folder)
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
            IncludeSubdirectories = true
        };
        FileSystemEventHandler onEvent = (_, args) =>
        {
            if (isRelevant(Path.GetRelativePath(folder, args.FullPath)))
            {
                RestartDebounce();
            }
        };
        watcher.Changed += onEvent;
        watcher.Created += onEvent;
        watcher.Deleted += onEvent;
        watcher.Renamed += (sender, args) => onEvent(sender, args);

        // The watcher loses events when its buffer overflows.
        // A refresh then reads whatever changed.
        watcher.Error += (_, _) => RestartDebounce();
        watcher.EnableRaisingEvents = true;
        return watcher;
    }

    // FileSystemWatcher raises its events on thread pool threads.
    // The timer is therefore reached under the lock.
    private void RestartDebounce()
    {
        lock (_lock)
        {
            if (!_isPaused)
            {
                _debounceTimer?.Change(DebounceDelay, Timeout.InfiniteTimeSpan);
            }
        }
    }

    // A change seen before a pause waits until the pause ends.
    // Another git process takes the index lock while it writes.
    // A refresh in that moment would read half of its work and waits until the lock is gone.
    private void OnQuiet()
    {
        lock (_lock)
        {
            if (_isPaused || IsIndexLockedByAnotherGit())
            {
                _debounceTimer?.Change(DebounceDelay, Timeout.InfiniteTimeSpan);
                return;
            }
        }

        _creatorContext.PostOrRun(() => Changed?.Invoke());
    }

    // Reads do not need the lock.
    // A lock older than MaxIndexLockWait therefore no longer delays the refresh.
    private bool IsIndexLockedByAnotherGit()
    {
        if (_indexLockPath is null || !File.Exists(_indexLockPath))
        {
            _indexLockSeenAt = null;
            return false;
        }

        _indexLockSeenAt ??= DateTime.UtcNow;
        return DateTime.UtcNow - _indexLockSeenAt < MaxIndexLockWait;
    }

    private void StopWatching()
    {
        foreach (var watcher in _watchers)
        {
            watcher.Dispose();
        }

        _watchers.Clear();
        _debounceTimer?.Dispose();
        _debounceTimer = null;
        _indexLockPath = null;
        _indexLockSeenAt = null;
        _isPaused = false;
    }

    private static bool IsWatchedGitEntry(string relativePath, string[] watchedEntries) =>
        watchedEntries.Contains(FirstEntryOf(relativePath))
        && !relativePath.EndsWith(LockFileExtension, StringComparison.Ordinal);

    private static string FirstEntryOf(string relativePath) =>
        relativePath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
}
