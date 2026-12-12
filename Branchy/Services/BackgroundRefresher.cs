namespace Branchy.Services;

/// <summary>
/// Decides when a change made outside Branchy is read.
/// A change seen while the window is inactive is read when the window becomes active again.
/// After a slow refresh the next one waits <see cref="BackoffFactor"/> times as long as it took.
/// In a large repository git status therefore runs at most a sixth of the time.
/// Changes that arrive while a refresh waits or runs are read by one refresh after it.
/// </summary>
/// <remarks>
/// Every member runs on the UI thread.
/// The flags therefore need no lock.
/// </remarks>
public sealed class BackgroundRefresher(Func<Task> refresh, TimeProvider time) : IDisposable
{
    private const int BackoffFactor = 5;

    private bool _isPending;
    private bool _isRunning;
    private bool _isDisposed;
    private DateTimeOffset _earliestNextStart;

    /// <summary>
    /// Asks for a refresh after a change made outside Branchy.
    /// </summary>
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

    /// <summary>
    /// Stops every refresh that waits.
    /// A refresh that runs finishes.
    /// </summary>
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
