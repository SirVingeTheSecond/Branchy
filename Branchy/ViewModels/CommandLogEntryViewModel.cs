using System.Globalization;
using Branchy.Models;
using Branchy.Services;

namespace Branchy.ViewModels;

public class CommandLogEntryViewModel(GitCommandRecord record)
{
    public string Time { get; } = record.StartedAt.ToLocalTime().ToString("HH:mm:ss", CultureInfo.CurrentCulture);

    public string CommandLine => record.CommandLine;

    public string Result { get; } = record.ExitCode switch
    {
        null => "Stopped",
        GitRunner.SuccessExitCode => "Done",
        var exitCode => $"Failed with exit code {exitCode}"
    };

    public string Output => record.Output;
}
