namespace Branchy.Models;

public record CommitFileChange(string Path, FileChangeKind Kind, string? OriginalPath = null);
