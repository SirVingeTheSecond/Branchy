using System.Text;

namespace Branchy.Services;

public static class GitQuotedPath
{
    private const char QuoteMark = '"';
    private const char Escape = '\\';
    private const int OctalDigits = 3;
    private const int OctalBase = 8;

    private static readonly Dictionary<char, char> CharactersByEscapeLetter = new()
    {
        ['a'] = '\a',
        ['b'] = '\b',
        ['t'] = '\t',
        ['n'] = '\n',
        ['v'] = '\v',
        ['f'] = '\f',
        ['r'] = '\r',
        [QuoteMark] = QuoteMark,
        [Escape] = Escape
    };

    public static string Unquote(string text)
    {
        if (!text.StartsWith(QuoteMark))
        {
            return text;
        }

        var bytes = new List<byte>();
        var position = 1;
        while (text[position] != QuoteMark)
        {
            if (text[position] != Escape)
            {
                Rune.DecodeFromUtf16(text.AsSpan(position), out var character, out var length);
                bytes.AddRange(Encoding.UTF8.GetBytes(character.ToString()));
                position += length;
            }
            else if (char.IsAsciiDigit(text[position + 1]))
            {
                bytes.Add(Convert.ToByte(text.Substring(position + 1, OctalDigits), OctalBase));
                position += 1 + OctalDigits;
            }
            else
            {
                bytes.Add((byte)CharactersByEscapeLetter[text[position + 1]]);
                position += 2;
            }
        }

        return Encoding.UTF8.GetString([.. bytes]);
    }
}
