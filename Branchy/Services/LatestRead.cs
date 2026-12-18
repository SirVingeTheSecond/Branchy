namespace Branchy.Services;

/// <summary>
/// Keeps only the newest of overlapping reads of one thing.
/// Starting a read cancels the read before it.
/// A read that a newer one replaced is dropped.
/// A replaced read that already finished is dropped too.
/// A slow old result therefore never overwrites a newer one.
/// </summary>
/// <remarks>
/// Every read starts and continues on the UI thread.
/// </remarks>
public class LatestRead
{
    private CancellationTokenSource? _current;

    /// <summary>
    /// Runs the read and passes its result to <paramref name="apply"/> unless a newer read replaced it.
    /// A failure is thrown only when the read is still the newest.
    /// </summary>
    public async Task RunAsync<T>(Func<CancellationToken, Task<T>> read, Action<T> apply)
    {
        // A cancellation can run the replaced read's continuation at once on this thread.
        // That read then has to find itself replaced already.
        var run = new CancellationTokenSource();
        var previous = _current;
        _current = run;
        previous?.Cancel();

        try
        {
            var result = await read(run.Token);
            if (_current == run)
            {
                apply(result);
            }
        }
        catch (Exception) when (_current != run)
        {
            // A newer read replaced this one.
            // Its failure, the cancellation included, no longer matters.
        }
        finally
        {
            // A newer read cancels only the current run.
            // A run is therefore disposed only after it stopped being current.
            if (_current == run)
            {
                _current = null;
            }

            run.Dispose();
        }
    }

    /// <summary>
    /// Cancels the running read and drops its result.
    /// </summary>
    public void Cancel()
    {
        var previous = _current;
        _current = null;
        previous?.Cancel();
    }
}
