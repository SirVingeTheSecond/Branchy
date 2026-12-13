namespace Branchy.ViewModels;

/// <summary>
/// The status text of a local operation that usually takes a few milliseconds.
/// The text appears only once the operation has run longer than <see cref="Delay"/>.
/// A quick operation therefore shows nothing in the status bar.
/// </summary>
/// <remarks>
/// Every member runs on the UI thread.
/// </remarks>
public sealed class DelayedStatus(TimeProvider time) : IDisposable
{
    public static readonly TimeSpan Delay = TimeSpan.FromSeconds(1);

    private CancellationTokenSource? _pendingShow;

    /// <summary>
    /// The operation's name with an ellipsis, such as "Staging...", once the delay has passed.
    /// Empty before that and after <see cref="Stop"/>.
    /// </summary>
    public string Text { get; private set; } = string.Empty;

    public event Action? TextChanged;

    /// <summary>
    /// The text of any running operation, such as "Pulling..." for "Pulling".
    /// A remote operation shows it at once and therefore uses it without the delay.
    /// </summary>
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
