namespace Branchy.Models;

/// <summary>
/// A file that a commit changed against its first parent.
/// </summary>
/// <param name="OriginalPath">The path before a rename, or null for any other change.</param>
public sealed record CommitFileChange(string Path, FileChangeKind Kind, string? OriginalPath = null);
