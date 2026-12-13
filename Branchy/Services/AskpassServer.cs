using System.IO.Pipes;

namespace Branchy.Services;

/// <summary>
/// Answers the prompts of git and ssh for a user name, a password, a passphrase or a new host key with a dialog in Branchy.
/// Git and ssh start Branchy.exe as their askpass program with the prompt as the only argument.
/// That second Branchy passes the prompt over a named pipe to this server and prints the answer for git.
/// The pipe accepts only processes of the same user.
/// </summary>
public sealed class AskpassServer : IDisposable
{
    /// <summary>
    /// Names the pipe for the askpass process.
    /// Branchy runs as the askpass program when it finds this variable.
    /// </summary>
    internal const string PipeVariable = "BRANCHY_ASKPASS_PIPE";

    // The askpass process sends its prompt as soon as it connects.
    private static readonly TimeSpan PromptReadTimeout = TimeSpan.FromSeconds(5);

    private readonly string _pipeName = $"branchy-askpass-{Guid.NewGuid():N}";
    private readonly Func<string, Task<string?>> _ask;
    private readonly ILogService _log;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _listening;

    /// <param name="askpassProgram">The Branchy executable that git and ssh start for a prompt.</param>
    /// <param name="ask">Shows the prompt and returns the answer, or null when the user cancels.</param>
    /// <param name="log">Receives a prompt that could not be answered.</param>
    public AskpassServer(string askpassProgram, Func<string, Task<string?>> ask, ILogService log)
    {
        _ask = ask;
        _log = log;
        Variables = new Dictionary<string, string>
        {
            ["GIT_ASKPASS"] = askpassProgram,
            ["SSH_ASKPASS"] = askpassProgram,

            // Without it ssh asks through SSH_ASKPASS only when it has no terminal.
            ["SSH_ASKPASS_REQUIRE"] = "force",

            [PipeVariable] = _pipeName
        };

        // The server listens on a pool thread.
        // A prompt therefore never waits for the UI thread to accept the connection.
        _listening = Task.Run(ListenAsync);
    }

    /// <summary>
    /// The variables that make git and ssh ask through this server.
    /// </summary>
    public IReadOnlyDictionary<string, string> Variables { get; }

    // The token source is not disposed.
    // A prompt that is still open when Branchy closes reads its token after this method returns.
    public void Dispose()
    {
        _stop.Cancel();
        _listening.Wait();
    }

    private async Task ListenAsync()
    {
        try
        {
            while (true)
            {
                var pipe = new NamedPipeServerStream(
                    _pipeName,
                    PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                try
                {
                    await pipe.WaitForConnectionAsync(_stop.Token);
                }
                catch
                {
                    await pipe.DisposeAsync();
                    throw;
                }

                // The answer is not awaited here.
                // A connection that never sends a prompt therefore cannot keep the next one waiting.
                _ = AnswerAsync(pipe);
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            _log.Error("Branchy stopped answering the credential prompts of git.", exception);
        }
    }

    private async Task AnswerAsync(NamedPipeServerStream pipe)
    {
        await using (pipe)
        {
            try
            {
                using var promptRead = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                promptRead.CancelAfter(PromptReadTimeout);
                var prompt = await AskpassMessage.ReadAsync(pipe, promptRead.Token)
                    ?? throw new InvalidDataException("The askpass process sent no prompt.");
                var answer = await _ask(prompt);
                await AskpassMessage.WriteAsync(pipe, answer, _stop.Token);
            }
            catch (Exception exception) when (exception is IOException or OperationCanceledException)
            {
                // The askpass process ended before it read the answer, or it sent no prompt in time.
                // Git then fails on its own and reports it.
            }
            catch (Exception exception)
            {
                _log.Error("Branchy could not answer a credential prompt of git.", exception);
            }
        }
    }
}
