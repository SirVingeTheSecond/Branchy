namespace Branchy.Services;

public enum AskpassPromptKind
{
    Text,
    Secret,

    // A question that ssh asks about a host key it has not seen before.
    YesNo
}

public static class AskpassPrompt
{
    private const string YesNoQuestionMarker = "(yes/no";
    private const string UserNamePromptStart = "Username";

    // Git and ssh send the prompt as free text with no field for its kind.
    // Git asks "Username for 'https://host': " and "Password for 'https://user@host': ".
    // Ssh asks "Enter passphrase for key '...': " and ends a host key question with "(yes/no/[fingerprint])?".
    public static AskpassPromptKind KindOf(string prompt) =>
        prompt.Contains(YesNoQuestionMarker, StringComparison.Ordinal) ? AskpassPromptKind.YesNo
        : prompt.StartsWith(UserNamePromptStart, StringComparison.Ordinal) ? AskpassPromptKind.Text
        : AskpassPromptKind.Secret;
}
