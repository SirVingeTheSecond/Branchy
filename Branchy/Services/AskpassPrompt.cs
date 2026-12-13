namespace Branchy.Services;

public enum AskpassPromptKind
{
    /// <summary>
    /// An answer that is shown while it is typed, such as a user name.
    /// </summary>
    Text,

    /// <summary>
    /// An answer that is hidden while it is typed, such as a password or a passphrase.
    /// </summary>
    Secret,

    /// <summary>
    /// A question that ssh asks about a host key it has not seen before.
    /// The answer is "yes" or "no".
    /// </summary>
    YesNo
}

public static class AskpassPrompt
{
    private const string YesNoQuestionMarker = "(yes/no";
    private const string UserNamePromptStart = "Username";

    /// <summary>
    /// Tells from the prompt's text what kind of answer git or ssh wants.
    /// Git asks "Username for 'https://host': " and "Password for 'https://user@host': ".
    /// Ssh asks "Enter passphrase for key '...': " and ends a host key question with "(yes/no/[fingerprint])?".
    /// Any prompt that is not recognized is treated as secret.
    /// Git and ssh send the prompt as free text with no field for its kind.
    /// Matching the text is therefore the only way to tell.
    /// </summary>
    public static AskpassPromptKind KindOf(string prompt) =>
        prompt.Contains(YesNoQuestionMarker, StringComparison.Ordinal) ? AskpassPromptKind.YesNo
        : prompt.StartsWith(UserNamePromptStart, StringComparison.Ordinal) ? AskpassPromptKind.Text
        : AskpassPromptKind.Secret;
}
