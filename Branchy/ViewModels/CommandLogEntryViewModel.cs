using Branchy.Models;
using Branchy.Services;

namespace Branchy.ViewModels;

public sealed class CommandLogEntryViewModel(GitCommandRecord record)
{
    private const string TimeFormat = "HH:mm:ss";

    public string Time { get; } = record.StartedAt.ToLocalTime().ToString(TimeFormat);

    public string CommandLine => record.CommandLine;

    public string Result { get; } = record.ExitCode switch
    {
        null => "Stopped",
        GitRunner.SuccessExitCode => "Done",
        var exitCode => $"Failed with exit code {exitCode}"
    };

    public string Output => record.Output;
}
