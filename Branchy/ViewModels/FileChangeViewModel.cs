using Branchy.Models;

namespace Branchy.ViewModels;

public sealed class FileChangeViewModel(FileChange change) : FileRowViewModel(change.Path, change.Kind)
{
    public FileChange Change { get; } = change;

    public DiffSource Source { get; } = new DiffSource.WorkingTreeFile(change);

    /// <summary>
    /// What each side did to a conflicted file, such as "Deleted by them".
    /// Null for any other change.
    /// </summary>
    public string? ConflictText { get; } = change.Conflict switch
    {
        null => null,
        ConflictKind.BothModified => "Both modified",
        ConflictKind.BothAdded => "Both added",
        ConflictKind.BothDeleted => "Both deleted",
        ConflictKind.AddedByUs => "Added by us",
        ConflictKind.AddedByThem => "Added by them",
        ConflictKind.DeletedByUs => "Deleted by us",
        ConflictKind.DeletedByThem => "Deleted by them",
        _ => throw new ArgumentOutOfRangeException(nameof(change), change.Conflict, "Unknown conflict kind.")
    };
}
