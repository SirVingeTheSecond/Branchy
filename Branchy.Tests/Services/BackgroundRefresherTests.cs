using Branchy.Services;
using FluentAssertions;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Branchy.Tests.Services;

public sealed class BackgroundRefresherTests
{
    private readonly FakeTimeProvider _time = new();
    private readonly BackgroundRefresher _refresher;
    private TimeSpan _refreshDuration = TimeSpan.Zero;
    private int _refreshes;

    public BackgroundRefresherTests()
    {
        _refresher = new BackgroundRefresher(RefreshAsync, _time);
    }

    [Fact]
    public void SetWindowActive_AfterARequestWhileInactive_RefreshesOnce()
    {
        _refresher.SetWindowActive(false);
        _refresher.Request();
        _refresher.Request();
        var refreshesWhileInactive = _refreshes;

        _refresher.SetWindowActive(true);

        refreshesWhileInactive.Should().Be(0);
        _refreshes.Should().Be(1);
    }

    [Fact]
    public void Request_AfterASlowRefresh_WaitsFiveTimesItsDuration()
    {
        _refreshDuration = TimeSpan.FromSeconds(2);
        _refresher.Request();

        _refresher.Request();
        _time.Advance(TimeSpan.FromSeconds(9));
        var refreshesBeforeTheWait = _refreshes;
        _time.Advance(TimeSpan.FromSeconds(1));

        refreshesBeforeTheWait.Should().Be(1);
        _refreshes.Should().Be(2);
    }

    [Fact]
    public void SetWindowActive_WithoutARequest_DoesNotRefresh()
    {
        _refresher.SetWindowActive(false);

        _refresher.SetWindowActive(true);

        _refreshes.Should().Be(0);
    }

    [Fact]
    public void Dispose_WhileARequestWaitsOutTheBackoff_DoesNotRefresh()
    {
        _refreshDuration = TimeSpan.FromSeconds(2);
        _refresher.Request();
        _refresher.Request();

        _refresher.Dispose();
        _time.Advance(TimeSpan.FromSeconds(10));

        _refreshes.Should().Be(1);
    }

    // The fake time stands for a git status that takes the set duration.
    private Task RefreshAsync()
    {
        _refreshes++;
        _time.Advance(_refreshDuration);
        return Task.CompletedTask;
    }
}
