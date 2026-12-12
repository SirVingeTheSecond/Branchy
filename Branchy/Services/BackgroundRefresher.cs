namespace Branchy.Services;

// Every member runs on the UI thread and the flags need no lock.
public class BackgroundRefresher(Func<Task> refresh, TimeProvider time) : IDisposable
{
    // The next refresh waits this many times as long as the last one took.
    // Git status then runs at most a sixth of the time in a large repository.
    private const int BackoffFactor = 5;

    private bool _isPending;
    private bool _isRunning;
    private bool _isDisposed;
    private DateTimeOffset _earliestNextStart;

    public void Request()
    {
        _isPending = true;
        StartIfReady();
    }

    public bool IsWindowActive { get; private set; } = true;

    public void SetWindowActive(bool isActive)
    {
        IsWindowActive = isActive;
        StartIfReady();
    }

    public void Dispose() => _isDisposed = true;

    private bool IsReady => _isPending && IsWindowActive && !_isDisposed;

    private void StartIfReady()
    {
        if (IsReady && !_isRunning)
        {
            _ = RunAsync();
        }
    }

    private async Task RunAsync()
    {
        _isRunning = true;
        try
        {
            while (IsReady)
            {
                var wait = _earliestNextStart - time.GetUtcNow();
                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait, time);
                    continue;
                }

                _isPending = false;
                var started = time.GetTimestamp();
                await refresh();
                _earliestNextStart = time.GetUtcNow() + time.GetElapsedTime(started) * BackoffFactor;
            }
        }
        finally
        {
            _isRunning = false;
        }
    }
}
