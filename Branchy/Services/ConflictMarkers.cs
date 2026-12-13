using System.Text;

namespace Branchy.Services;

/// <summary>
/// Finds the lines git writes around the two versions of a conflicting part of a file.
/// Git writes them with its default marker size of 7.
/// git-gui asks before it stages a file that still has them.
/// </summary>
public static class ConflictMarkers
{
    private const string Start = "<<<<<<< ";
    private const string Separator = "=======";
    private const string End = ">>>>>>> ";

    // Git counts a file with a NUL byte in its first 8000 bytes as binary and writes no markers into it.
    private const int BinaryCheckLength = 8000;

    /// <summary>
    /// Whether a line of the text file starts with a start or end marker or is the separator.
    /// A missing file and a binary file have none.
    /// </summary>
    public static async Task<bool> AreInFileAsync(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        await using var file = File.OpenRead(path);
        var start = new byte[BinaryCheckLength];
        var startLength = await file.ReadAtLeastAsync(start, BinaryCheckLength, throwOnEndOfStream: false);
        if (start.AsSpan(0, startLength).Contains((byte)0))
        {
            return false;
        }

        file.Position = 0;
        using var reader = new StreamReader(file, Encoding.UTF8);
        while (await reader.ReadLineAsync() is { } line)
        {
            if (IsMarker(line))
            {
                return true;
            }
        }

        return false;
    }

    // ReadLineAsync already removes a carriage return before the line feed.
    private static bool IsMarker(string line) =>
        line.StartsWith(Start, StringComparison.Ordinal) || line.StartsWith(End, StringComparison.Ordinal) || line == Separator;
}
