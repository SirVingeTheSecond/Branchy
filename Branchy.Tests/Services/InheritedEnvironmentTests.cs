using Branchy.Services;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

[CollectionDefinition(nameof(InheritedEnvironmentTests), DisableParallelization = true)]
public sealed class InheritedEnvironmentCollection;

/// <summary>
/// Sets git variables on the test process itself.
/// No other test runs meanwhile because every git process would inherit them.
/// </summary>
[Collection(nameof(InheritedEnvironmentTests))]
public sealed class InheritedEnvironmentTests : IDisposable
{
    private readonly GitCliService _git = new();
    private readonly TempGitRepository _repository = new();
    private readonly TempGitRepository _otherRepository = new();

    public void Dispose()
    {
        foreach (var name in GitRunner.InheritedVariablesToRemove)
        {
            Environment.SetEnvironmentVariable(name, null);
        }

        _repository.Dispose();
        _otherRepository.Dispose();
    }

    [Fact]
    public async Task GetStatusAsync_WithGitDirectoryInheritedFromTheParent_ReadsTheOpenedRepository()
    {
        _repository.WriteFile("file.txt", "content");
        Environment.SetEnvironmentVariable("GIT_DIR", _otherRepository.FullPath(".git"));

        var status = await _git.GetStatusAsync(_repository.Path, TestContext.Current.CancellationToken);

        status.Changes.Select(change => change.Path).Should().Equal("file.txt");
    }
}
