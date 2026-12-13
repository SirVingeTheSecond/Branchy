namespace Branchy.Models;

public enum OperationInProgress
{
    None,
    Merge,
    Rebase,
    CherryPick,
    Revert
}
