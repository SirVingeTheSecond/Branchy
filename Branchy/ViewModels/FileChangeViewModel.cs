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
    }

    public FileChange Change { get; }

    public string Path => Change.Path;

    public FileChangeKind Kind => Change.Kind;

    public string FileName { get; }

    public string Folder { get; }

    public bool HasFolder => Folder.Length > 0;

    public string KindLetter { get; }
}
