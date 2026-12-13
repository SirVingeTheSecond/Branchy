using Branchy.Services;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

public sealed class AskpassPromptTests
{
    [Theory]
    [InlineData("Username for 'https://example.com': ", AskpassPromptKind.Text)]
    [InlineData("Enter passphrase for key '/c/Users/alice/.ssh/id_ed25519': ", AskpassPromptKind.Secret)]
    [InlineData("Are you sure you want to continue connecting (yes/no/[fingerprint])? ", AskpassPromptKind.YesNo)]
    public void KindOf_WithAPromptOfGitOrSsh_TellsWhatAnswerItWants(string prompt, AskpassPromptKind kind)
    {
        AskpassPrompt.KindOf(prompt).Should().Be(kind);
    }
}
