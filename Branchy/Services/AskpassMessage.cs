using System.Buffers.Binary;
using System.Text;

namespace Branchy.Services;

/// <summary>
/// Sends a prompt or an answer over the askpass pipe as a length and UTF-8 text.
/// A length of -1 is an answer the user cancelled.
/// </summary>
internal static class AskpassMessage
{
    // A prompt or an answer is one line of text.
    // A longer message comes from no prompt of git or ssh and is refused before it is read.
    private const int MaxLength = 64 * 1024;

    private const int NoAnswerLength = -1;
    private const int LengthSize = sizeof(int);

    public static async Task WriteAsync(Stream stream, string? text, CancellationToken cancellationToken)
    {
        var bytes = text is null ? [] : Encoding.UTF8.GetBytes(text);
        if (bytes.Length > MaxLength)
        {
            throw new InvalidDataException($"An askpass message has {bytes.Length} bytes, more than the {MaxLength} allowed.");
        }

        var length = new byte[LengthSize];
        BinaryPrimitives.WriteInt32LittleEndian(length, text is null ? NoAnswerLength : bytes.Length);
        await stream.WriteAsync(length, cancellationToken);
        await stream.WriteAsync(bytes, cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    public static async Task<string?> ReadAsync(Stream stream, CancellationToken cancellationToken)
    {
        var lengthBytes = new byte[LengthSize];
        await stream.ReadExactlyAsync(lengthBytes, cancellationToken);
        var length = BinaryPrimitives.ReadInt32LittleEndian(lengthBytes);
        if (length == NoAnswerLength)
        {
            return null;
        }

        if (length is < 0 or > MaxLength)
        {
            throw new InvalidDataException($"An askpass message claims {length} bytes, outside 0 to {MaxLength}.");
        }

        var bytes = new byte[length];
        await stream.ReadExactlyAsync(bytes, cancellationToken);
        return Encoding.UTF8.GetString(bytes);
    }
}
