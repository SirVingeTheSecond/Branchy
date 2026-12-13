using Branchy.Models;

namespace Branchy.Services;

/// <summary>
/// Parses <c>git diff-tree -r -z --name-status -M</c>.
/// Each file is its status letters and its path, each ended by a NUL byte.
/// A rename has a score after its R and both its old and its new path.
/// </summary>
public static class DiffTreeParser
{
    private const char FieldSeparator = '\0';
    private const char RenamePrefix = 'R';

    public static IReadOnlyList<CommitFileChange> Parse(string output)
    {
        var fields = output.Split(FieldSeparator, StringSplitOptions.RemoveEmptyEntries);
        var files = new List<CommitFileChange>();
        for (var position = 0; position < fields.Length; position += 2)
        {
            var status = fields[position];
            if (status[0] == RenamePrefix)
            {
                files.Add(new CommitFileChange(fields[position + 2], FileChangeKind.Renamed, fields[position + 1]));
                position++;
            }
            else
            {
                files.Add(new CommitFileChange(fields[position + 1], KindOf(status)));
            }
        }

        return files;
    }

    // A type change, such as a file replaced by a symbolic link, is shown as a modification.
    // Copies are not detected without -C and unmerged files do not occur between two commits.
    private static FileChangeKind KindOf(string status) => status switch
    {
        "M" or "T" => FileChangeKind.Modified,
        "A" => FileChangeKind.Added,
        "D" => FileChangeKind.Deleted,
        _ => throw new FormatException($"Unexpected status {status} in the output of git diff-tree.")
    };
}
