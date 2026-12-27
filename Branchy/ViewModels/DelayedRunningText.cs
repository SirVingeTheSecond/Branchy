namespace Branchy.ViewModels;

// A local operation usually takes a few milliseconds and shows no text unless it runs longer than Delay.
// Every member runs on the UI thread.
public class DelayedRunningText(TimeProvider time) : IDisposable
{
    private static readonly TimeSpan Delay = TimeSpan.FromSeconds(1);

    private CancellationTokenSource? _pendingShow;

    public string Text { get; private set; } = string.Empty;

    public event Action? TextChanged;

    // A remote operation shows this text at once without the delay.
    public static string RunningText(string operationName) => $"{operationName}...";

    public void Start(string operationName)
    {
        Stop();
        _pendingShow = new CancellationTokenSource();
        _ = ShowAfterDelayAsync(RunningText(operationName), _pendingShow.Token);
    }

    public void Stop()
    {
        _pendingShow?.Cancel();
        _pendingShow?.Dispose();
        _pendingShow = null;
        SetText(string.Empty);
    }

    public void Dispose() => Stop();

    private async Task ShowAfterDelayAsync(string text, CancellationToken cancellationToken)
    {
        await Task.Delay(Delay, time, cancellationToken)
            .ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);

        // The delay can end on a timer thread just before Stop runs on the UI thread.
        // This continuation then runs after Stop and must not show the text.
        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        SetText(text);
    }

    private void SetText(string text)
    {
        if (text == Text)
        {
            return;
        }

        Text = text;
        TextChanged?.Invoke();
    }
}
