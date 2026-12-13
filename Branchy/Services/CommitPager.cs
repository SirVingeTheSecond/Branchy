using Branchy.Models;

namespace Branchy.Services;

/// <summary>
/// Groups the commits of a log that arrive one by one into pages for the UI thread.
/// The first page goes out at <see cref="FirstPageSize"/> commits so that the top of the history shows at once.
/// Each later page goes out once <see cref="PageInterval"/> has passed since the page before it, or at <see cref="MaxPageSize"/> commits.
/// <see cref="Finish"/> sends the rest.
/// </summary>
/// <remarks>
/// Git Extensions publishes after 100 commits and then every 500 milliseconds.
/// The time is checked when a commit arrives.
/// A git that stops writing for a while therefore sends its page with its next commit.
/// </remarks>
public sealed class CommitPager(TimeProvider time, Action<IReadOnlyList<Commit>> onPage)
{
    public const int FirstPageSize = 100;

    /// <summary>
    /// Bounds the work of appending one page on the UI thread.
    /// </summary>
    public const int MaxPageSize = 5_000;

    public static readonly TimeSpan PageInterval = TimeSpan.FromMilliseconds(500);

    private List<Commit> _page = [];
    private bool _isFirstPageSent;
    private long _lastPageSentAt;

    public void Add(Commit commit)
    {
        _page.Add(commit);
        if (IsPageComplete())
        {
            Send();
        }
    }

    public void Finish()
    {
        if (_page.Count > 0)
        {
            Send();
        }
    }

    private bool IsPageComplete() => _isFirstPageSent
        ? _page.Count == MaxPageSize || time.GetElapsedTime(_lastPageSentAt) >= PageInterval
        : _page.Count == FirstPageSize;

    private void Send()
    {
        onPage(_page);
        _page = [];
        _isFirstPageSent = true;
        _lastPageSentAt = time.GetTimestamp();
    }
}
