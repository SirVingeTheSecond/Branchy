using System.Globalization;
using Branchy.Models;
using Branchy.Services;

namespace Branchy.ViewModels;

public class CommandLogEntryViewModel(CommandLogEntry entry)
{
    public string TimeText { get; } = entry.StartedAt.ToLocalTime().ToString("HH:mm:ss", CultureInfo.CurrentCulture);

    public string CommandLine => entry.CommandLine;

    public string ResultText { get; } = entry.ExitCode switch
    {
        null => "Stopped",
        GitRunner.SuccessExitCode => "Done",
        var exitCode => $"Failed with exit code {exitCode}"
    };

    public string Output => entry.Output;
}
