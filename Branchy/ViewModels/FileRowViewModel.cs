using Branchy.Models;

namespace Branchy.ViewModels;

public abstract class FileRowViewModel
{
    protected FileRowViewModel(string path, string kindLetter)
    {
        Path = path;
        // The path of a nested working tree ends with a separator that belongs to its name.
        var lastSeparator = path.TrimEnd(GitPath.Separator).LastIndexOf(GitPath.Separator);
        FileName = path[(lastSeparator + 1)..];
        Folder = lastSeparator < 0 ? string.Empty : path[..lastSeparator];
        KindLetter = kindLetter;
    }

    public string Path { get; }

    public string FileName { get; }

    public string Folder { get; }

    public string KindLetter { get; }

    protected static string LetterOf(FileChangeKind kind) => kind switch
    {
        FileChangeKind.Modified => "M",
        FileChangeKind.Added => "A",
        FileChangeKind.Deleted => "D",
        FileChangeKind.Renamed => "R",
        FileChangeKind.Untracked => "?",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown file change kind.")
    };
}
