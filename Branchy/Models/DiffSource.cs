namespace Branchy.Models;

public abstract record DiffSource
{
    private DiffSource()
    {
    }

    public record WorkingTreeFile(FileChange Change) : DiffSource;

    public record CommitFile(CommitComparison Comparison, CommitFileChange File) : DiffSource;
}
