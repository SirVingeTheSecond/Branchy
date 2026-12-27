using System.Text;

namespace Branchy.Services;

// Git quotes a path with a double quote, a backslash, a control character or, with core.quotePath, a byte above 127.
// It writes a character with a letter escape such as \t with that escape and any other such byte as a backslash and three octal digits.
public static class GitQuotedPath
{
    private const char QuoteMark = '"';
    private const char Escape = '\\';
    private const int OctalDigits = 3;
    private const int OctalBase = 8;
    private const char DeleteCharacter = '\x7f';
    private const char FirstPrintableCharacter = ' ';

    private static readonly Dictionary<char, char> EscapeLettersByCharacter = new()
    {
        ['\a'] = 'a',
        ['\b'] = 'b',
        ['\t'] = 't',
        ['\n'] = 'n',
        ['\v'] = 'v',
        ['\f'] = 'f',
        ['\r'] = 'r',
        [QuoteMark] = QuoteMark,
        [Escape] = Escape
    };

    // A character above 127 stays as it is, the way git writes it with core.quotePath set to false.
    public static string Quote(string path)
    {
        if (!path.Any(NeedsEscape))
        {
            return path;
        }

        var quoted = new StringBuilder().Append(QuoteMark);
        foreach (var character in path)
        {
            if (EscapeLettersByCharacter.TryGetValue(character, out var letter))
            {
                quoted.Append(Escape).Append(letter);
            }
            else if (NeedsEscape(character))
            {
                quoted.Append(Escape).Append(Convert.ToString(character, OctalBase).PadLeft(OctalDigits, '0'));
            }
            else
            {
                quoted.Append(character);
            }
        }

        return quoted.Append(QuoteMark).ToString();
    }

    private static bool NeedsEscape(char character) =>
        character is QuoteMark or Escape or DeleteCharacter or < FirstPrintableCharacter;
}
