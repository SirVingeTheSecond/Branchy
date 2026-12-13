using Branchy.Models;

namespace Branchy.ViewModels;

public static class OperationInProgressNames
{
    /// <summary>
    /// Returns what the operation does, such as "Merging", or an empty text for none.
    /// </summary>
    public static string Of(OperationInProgress operation) => operation switch
    {
        OperationInProgress.None => string.Empty,
        OperationInProgress.Merge => "Merging",
        OperationInProgress.Rebase => "Rebasing",
        OperationInProgress.CherryPick => "Cherry-picking",
        OperationInProgress.Revert => "Reverting",
        _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, "Unknown operation in progress.")
    };
}
