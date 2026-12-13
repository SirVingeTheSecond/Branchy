using Branchy.Models;
using Branchy.ViewModels;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.ViewModels;

public sealed class CommandLogViewModelTests
{
    private readonly ViewModelTestContext _context = new();

    [Fact]
    public async Task Entries_AfterMoreCommandsThanTheBound_KeepsTheNewestFirst()
    {
        using var workspace = await _context.OpenWorkspaceAsync();
        var commandLines = Enumerable.Range(0, CommandLogViewModel.MaxEntries + 1).Select(index => $"git add -- {index}.txt").ToList();

        foreach (var commandLine in commandLines)
        {
            _context.Git.Log(new GitCommandRecord(workspace.Repository.Path, commandLine, DateTimeOffset.Now, 0, string.Empty));
        }

        workspace.CommandLog.Entries.Select(entry => entry.CommandLine).Should().Equal(Enumerable.Reverse(commandLines).Take(CommandLogViewModel.MaxEntries));
    }
}
