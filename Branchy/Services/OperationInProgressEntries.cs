namespace Branchy.Services;

/// <summary>
/// The entries git keeps in the git folder of a worktree while an operation is stopped halfway.
/// MERGE_HEAD is always a file.
/// CHERRY_PICK_HEAD and REVERT_HEAD are files only when the repository keeps its refs in files.
/// With reftable they are refs in the ref store.
/// </summary>
internal static class OperationInProgressEntries
{
    public const string MergeHead = "MERGE_HEAD";
    public const string CherryPickHead = "CHERRY_PICK_HEAD";
    public const string RevertHead = "REVERT_HEAD";

    /// <summary>
    /// The folder of a rebase that git runs with its merge backend, the default.
    /// </summary>
    public const string RebaseMerge = "rebase-merge";

    /// <summary>
    /// The folder of a rebase with the apply backend and of "git am".
    /// </summary>
    public const string RebaseApply = "rebase-apply";

    /// <summary>
    /// The folder of a cherry-pick or revert of several commits.
    /// Its todo file lists the commits still to go after the user committed a resolved conflict.
    /// </summary>
    public const string Sequencer = "sequencer";

    public static readonly string[] All = [MergeHead, CherryPickHead, RevertHead, RebaseMerge, RebaseApply, Sequencer];
}
