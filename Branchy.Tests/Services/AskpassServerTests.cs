using Branchy.Services;
using Branchy.Tests.Support;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

/// <summary>
/// Runs real git with the Branchy executable from the test output as its askpass program.
/// "credential fill" asks for a user name and a password when no credential helper answers.
/// </summary>
public class AskpassServerTests : IDisposable
{
    private const string CredentialRequest = "protocol=https\nhost=example.invalid\n\n";

    private readonly TemporaryGitRepository _gitRepository = new();
    private readonly List<string> _prompts = [];

    public void Dispose() => _gitRepository.Dispose();

    // The password has a character outside ASCII.
    // The console encoding of Windows would change it on its way to git.
    [Fact]
    public async Task Variables_GivenToGit_AnswersItsCredentialPrompts()
    {
        using var server = CreateServer(prompt => prompt.StartsWith("Username") ? "alice" : "p\u00e4ssword");

        var result = await FillCredentialAsync(server);

        result.StandardOutput.Split('\n').Should().Contain(["username=alice", "password=p\u00e4ssword"]);
        _prompts.Should().HaveCount(2);
    }

    private AskpassServer CreateServer(Func<string, string?> answer) =>
        new(BranchyExecutable(), prompt => Task.FromResult(Record(prompt, answer)));

    private string? Record(string prompt, Func<string, string?> answer)
    {
        lock (_prompts)
        {
            _prompts.Add(prompt);
        }

        return answer(prompt);
    }

    private Task<GitResult> FillCredentialAsync(AskpassServer server) =>
        new GitRunner(server.Variables).RunAsync(
            new GitCommand(_gitRepository.Path, ["-c", "credential.helper=", "credential", "fill"]) { StandardInput = CredentialRequest },
            TestContext.Current.CancellationToken);

    private static string BranchyExecutable() =>
        Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "Branchy.exe" : "Branchy");
}
