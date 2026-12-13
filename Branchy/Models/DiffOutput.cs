namespace Branchy.Models;

// Text is empty when git printed more than MaxDiffLength characters.
public record DiffOutput(string Text, bool IsOverLimit)
{
    // 16 is about 280,000 lines of 60 characters, far more than a person reads.
    public const int MaxDiffMebibytes = 16;

    public const int MaxDiffLength = MaxDiffMebibytes * CharactersPerMebibyte;

    private const int CharactersPerMebibyte = 1024 * 1024;
}
