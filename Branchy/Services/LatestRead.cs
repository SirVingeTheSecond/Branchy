namespace Branchy.Services;

// Starting a read cancels the read before it so that a slow old result never overwrites a newer one.
// Every read starts and continues on the UI thread.
public class LatestRead
{
    private CancellationTokenSource? _current;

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
            // A newer read replaced this one and its failure, the cancellation included, no longer matters.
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

    public void Cancel()
    {
        var previous = _current;
        _current = null;
        previous?.Cancel();
    }
}
