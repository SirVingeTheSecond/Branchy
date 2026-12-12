using FluentAssertions;
using Xunit;

namespace Branchy.Tests.ViewModels;

public sealed class ErrorBannerViewModelTests
{
    private readonly ViewModelTestContext _context = new();

    [Fact]
    public void Report_WithALowerCaseMessage_ShowsItCapitalized()
    {
        _context.ErrorBanner.Report(new InvalidOperationException("pathspec did not match"));

        _context.ErrorBanner.Message.Should().Be("Pathspec did not match");
    }
}
