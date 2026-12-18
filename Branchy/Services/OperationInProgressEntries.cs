namespace Branchy.Services;

public static class OperationInProgressEntries
{
    public const string MergeHead = "MERGE_HEAD";
    public const string CherryPickHead = "CHERRY_PICK_HEAD";
    public const string RevertHead = "REVERT_HEAD";

    public const string RebaseMerge = "rebase-merge";

    public const string RebaseApply = "rebase-apply";

    public const string Sequencer = "sequencer";

    public static readonly string[] All = [MergeHead, CherryPickHead, RevertHead, RebaseMerge, RebaseApply, Sequencer];
}
