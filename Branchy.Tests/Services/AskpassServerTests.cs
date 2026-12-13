using System.Diagnostics;
using System.IO.Pipes;
using Branchy.Services;
using Branchy.Tests.Fakes;
using FluentAssertions;
using Xunit;

namespace Branchy.Tests.Services;

/// <summary>
/// Runs real git with the Branchy executable from the test output as its askpass program.
/// "credential fill" asks for a user name and a password when no credential helper answers.
/// </summary>
public sealed class AskpassServerTests : IDisposable
{
    private const string CredentialRequest = "protocol=https\nhost=example.invalid\n\n";

    private readonly TempGitRepository _repository = new();
    private readonly List<string> _prompts = [];

    public void Dispose() => _repository.Dispose();

    // The password has a character outside ASCII.
    // The console encoding of Windows would change it on its way to git.
    [Fact]
    public async Task Environment_GivenToGit_AnswersItsCredentialPrompts()
    {
        using var server = CreateServer(prompt => prompt.StartsWith("Username") ? "alice" : "p\u00e4ssword");

        var result = await FillCredentialAsync(server);

        result.Output.Split('\n').Should().Contain(["username=alice", "password=p\u00e4ssword"]);
        _prompts.Should().HaveCount(2);
    }

    [Fact]
    public async Task Environment_WithACancelledPrompt_MakesGitFail()
    {
        using var server = CreateServer(_ => null);

        var fill = () => FillCredentialAsync(server);

        await fill.Should().ThrowAsync<GitException>();
        _prompts.Should().ContainSingle();
    }

    // The server gives up on a silent connection after 5 seconds.
    // Git must be answered well before that.
    [Fact]
    public async Task Environment_WhileAnotherConnectionSendsNothing_AnswersGitAtOnce()
    {
        var allowedTime = TimeSpan.FromSeconds(3);
        using var server = CreateServer(_ => "answer");
        await using var silentConnection = new NamedPipeClientStream(".", server.Variables[AskpassServer.PipeVariable], PipeDirection.InOut);
        await silentConnection.ConnectAsync(TestContext.Current.CancellationToken);
        var stopwatch = Stopwatch.StartNew();

        var result = await FillCredentialAsync(server);

        result.Output.Split('\n').Should().Contain("password=answer");
        stopwatch.Elapsed.Should().BeLessThan(allowedTime);
    }

    private AskpassServer CreateServer(Func<string, string?> answer) =>
        new(BranchyExecutable(), prompt => Task.FromResult(Record(prompt, answer)), new FakeLogService());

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
            new GitCommand(_repository.Path, ["-c", "credential.helper=", "credential", "fill"]) { StandardInput = CredentialRequest },
            TestContext.Current.CancellationToken);

    private static string BranchyExecutable() =>
        Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "Branchy.exe" : "Branchy");
}
