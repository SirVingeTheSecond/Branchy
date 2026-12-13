using Branchy.Models;

namespace Branchy.ViewModels;

public sealed class FileChangeViewModel
{
    // Git separates the folders of a path with a forward slash on every platform.
    private const char PathSeparator = '/';

    public FileChangeViewModel(FileChange change)
    {
        Change = change;

        var lastSeparator = Path.LastIndexOf(PathSeparator);
        FileName = Path[(lastSeparator + 1)..];
        Folder = lastSeparator < 0 ? string.Empty : Path[..lastSeparator];
        KindLetter = change.Kind switch
        {
            FileChangeKind.Modified => "M",
            FileChangeKind.Added => "A",
            FileChangeKind.Deleted => "D",
            FileChangeKind.Renamed => "R",
            FileChangeKind.Untracked => "?",
            FileChangeKind.Conflicted => "U",
            _ => throw new ArgumentOutOfRangeException(nameof(change), change.Kind, "Unknown file change kind.")
        };
        ConflictText = change.Conflict switch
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

    public FileChange Change { get; }

    public string Path => Change.Path;

    public string FileName { get; }

    public string Folder { get; }

    public string KindLetter { get; }

    /// <summary>
    /// What each side did to a conflicted file, such as "Deleted by them".
    /// Null for any other change.
    /// </summary>
    public string? ConflictText { get; }
}
