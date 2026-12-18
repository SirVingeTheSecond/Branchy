using Branchy.Models;

namespace Branchy.ViewModels;

public abstract class FileRowViewModel
{
    // Git separates the folders of a path with a forward slash on every platform.
    private const char PathSeparator = '/';

    protected FileRowViewModel(string path, FileChangeKind kind)
    {
        Path = path;
        var lastSeparator = path.LastIndexOf(PathSeparator);
        FileName = path[(lastSeparator + 1)..];
        Folder = lastSeparator < 0 ? string.Empty : path[..lastSeparator];
        KindLetter = kind switch
        {
            FileChangeKind.Modified => "M",
            FileChangeKind.Added => "A",
            FileChangeKind.Deleted => "D",
            FileChangeKind.Renamed => "R",
            FileChangeKind.Untracked => "?",
            FileChangeKind.Conflicted => "U",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown file change kind.")
        };
    }

    public string Path { get; }

    public string FileName { get; }

    public string Folder { get; }

    public string KindLetter { get; }
}
