using Branchy.Models;
using Branchy.Services;
using FluentAssertions;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Branchy.Tests.Services;

public sealed class CommitPagerTests
{
    private static readonly Commit AnyCommit = new("id", "id", [], "Author", DateTimeOffset.UnixEpoch, "Subject", []);

    // The first page waits for its size even when the interval has passed.
    // After it the interval sends a page and the size limit sends one without the interval.
    [Fact]
    public void Add_WithFakeTime_PublishesPagesAtTheirLimits()
    {
        var time = new FakeTimeProvider();
        var pageSizes = new List<int>();
        var pager = new CommitPager(time, page => pageSizes.Add(page.Count));

        time.Advance(CommitPager.PageInterval);
        Add(pager, CommitPager.FirstPageSize);
        Add(pager, 10);
        time.Advance(CommitPager.PageInterval);
        Add(pager, 1);
        Add(pager, CommitPager.MaxPageSize);
        Add(pager, 3);
        pager.Finish();

        pageSizes.Should().Equal(CommitPager.FirstPageSize, 11, CommitPager.MaxPageSize, 3);
    }

    private static void Add(CommitPager pager, int count)
    {
        for (var commit = 0; commit < count; commit++)
        {
            pager.Add(AnyCommit);
        }
    }
}
