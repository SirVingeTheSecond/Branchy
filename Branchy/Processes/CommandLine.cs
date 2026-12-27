using System.Text;

namespace Branchy.Processes;

// Windows passes one string to a process.
// The C runtime of the process splits it into arguments.
// A backslash is an escape character only before a quote.
public static class CommandLine
{
    public static string Of(string fileName, IReadOnlyList<string> arguments) =>
        string.Join(' ', arguments.Select(Quote).Prepend(fileName));

    private static string Quote(string argument)
    {
        var quoted = new StringBuilder("\"");
        var backslashes = 0;
        foreach (var character in argument)
        {
            if (character == '"')
            {
                quoted.Append('\\', backslashes + 1);
            }

            backslashes = character == '\\' ? backslashes + 1 : 0;
            quoted.Append(character);
        }

        return quoted.Append('\\', backslashes).Append('"').ToString();
    }
}
