using Branchy.Models;

namespace Branchy.Services;

// Git Extensions publishes after 100 commits and then every 500 milliseconds.
// The time is checked only when a commit arrives.
// A git that stops writing for a while therefore sends its page with its next commit.
public class CommitPager(TimeProvider time, Action<IReadOnlyList<Commit>> onPage)
{
    public const int FirstPageSize = 100;

    // Bounds the work of appending one page on the UI thread.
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
