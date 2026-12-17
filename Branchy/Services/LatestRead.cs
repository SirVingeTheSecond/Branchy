namespace Branchy.Services;

/// <summary>
/// Keeps only the newest of overlapping reads of one thing.
/// Starting a read cancels the read before it.
/// A read that a newer one replaced is dropped.
/// A replaced read that already finished is dropped too.
/// A slow old result therefore never overwrites a newer one.
/// </summary>
public class LatestRead
{
    private readonly Lock _lock = new();
    private CancellationTokenSource? _current;

    /// <summary>
    /// Runs the read and passes its result to <paramref name="apply"/> unless a newer read replaced it.
    /// A failure is thrown only when the read is still the newest.
    /// </summary>
    public async Task RunAsync<T>(Func<CancellationToken, Task<T>> read, Action<T> apply)
    {
        var run = new CancellationTokenSource();
        lock (_lock)
        {
            // A cancellation can run the replaced read's continuation at once on this thread.
            // That read then has to find itself replaced already.
            var previous = _current;
            _current = run;
            previous?.Cancel();
        }

        try
        {
            var result = await read(run.Token);

            // The check and the apply happen under one lock.
            // A newer read can therefore not slip in between them.
            lock (_lock)
            {
                if (_current == run)
                {
                    apply(result);
                }
            }
        }
        catch (Exception) when (IsReplaced(run))
        {
            // A newer read replaced this one.
            // Its failure, the cancellation included, no longer matters.
        }
        finally
        {
            // A run cancels the one before it under the lock.
            // A run is therefore disposed only after it stopped being current.
            lock (_lock)
            {
                if (_current == run)
                {
                    _current = null;
                }
            }

            run.Dispose();
        }
    }

    /// <summary>
    /// Cancels the running read and drops its result.
    /// </summary>
    public void Cancel()
    {
        lock (_lock)
        {
            var previous = _current;
            _current = null;
            previous?.Cancel();
        }
    }

    private bool IsReplaced(CancellationTokenSource run)
    {
        lock (_lock)
        {
            return _current != run;
        }
    }
}
