namespace Branchy.Models;

/// <summary>
/// What git printed for a diff.
/// </summary>
/// <param name="IsOverLimit">Whether git printed more than <see cref="MaxDiffLength"/> characters and the read stopped.
/// <paramref name="Text"/> is then empty.</param>
public sealed record DiffRead(string Text, bool IsOverLimit)
{
    /// <summary>
    /// The size of <see cref="MaxDiffLength"/> in mebibytes of characters.
    /// 16 is about 280,000 lines of 60 characters, far more than a person reads.
    /// </summary>
    public const int MaxDiffMebibytes = 16;

    /// <summary>
    /// The most characters of a diff Branchy reads.
    /// </summary>
    public const int MaxDiffLength = MaxDiffMebibytes * CharactersPerMebibyte;

    private const int CharactersPerMebibyte = 1024 * 1024;
}
