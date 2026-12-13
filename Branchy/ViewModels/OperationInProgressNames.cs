using Branchy.Models;

namespace Branchy.ViewModels;

public static class OperationInProgressNames
{
    public static string GerundOf(OperationInProgress operation) => operation switch
    {
        OperationInProgress.None => string.Empty,
        OperationInProgress.Merge => "Merging",
        OperationInProgress.Rebase => "Rebasing",
        OperationInProgress.CherryPick => "Cherry-picking",
        OperationInProgress.Revert => "Reverting",
        _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Unknown operation in progress.")
    };

    public static string NounOf(OperationInProgress operation) => operation switch
    {
        OperationInProgress.Merge => "merge",
        OperationInProgress.Rebase => "rebase",
        OperationInProgress.CherryPick => "cherry-pick",
        OperationInProgress.Revert => "revert",
        _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "No operation is in progress.")
    };
}
