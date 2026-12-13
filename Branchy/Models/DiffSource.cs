namespace Branchy.Models;

/// <summary>
/// What the diff pane shows: a changed file of the working tree or a file a commit changed.
/// </summary>
public abstract record DiffSource
{
    private DiffSource()
    {
    }

    /// <summary>
    /// A staged or unstaged change, whose lines can be staged, unstaged and discarded.
    /// </summary>
    public sealed record WorkingTreeFile(FileChange Change) : DiffSource;

    /// <summary>
    /// A file of a commit, shown read only.
    /// </summary>
    public sealed record CommitFile(Commit Commit, CommitFileChange File) : DiffSource;
}
