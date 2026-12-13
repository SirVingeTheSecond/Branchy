using System.IO.Pipes;
using System.Text;

namespace Branchy.Services;

/// <summary>
/// Branchy as the askpass program that git or ssh starts for one prompt.
/// It asks the running Branchy through the pipe of <see cref="AskpassServer"/>.
/// </summary>
internal static class AskpassClient
{
    private const int AnsweredExitCode = 0;
    private const int NotAnsweredExitCode = 1;

    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Writes the answer of the running Branchy to the output and returns the exit code for git.
    /// Git treats any other code than 0 as no answer and fails.
    /// That happens when the user cancels or the running Branchy cannot be reached.
    /// </summary>
    public static async Task<int> RunAsync(string pipeName, string prompt, Stream output)
    {
        try
        {
            await using var pipe = new NamedPipeClientStream(
                ".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(ConnectTimeout, CancellationToken.None);
            await AskpassMessage.WriteAsync(pipe, prompt, CancellationToken.None);

            // The user takes as long as they need to answer.
            var answer = await AskpassMessage.ReadAsync(pipe, CancellationToken.None);
            if (answer is null)
            {
                return NotAnsweredExitCode;
            }

            // Git reads the answer as UTF-8.
            // The console encoding of Windows would change every character outside ASCII.
            await output.WriteAsync(Encoding.UTF8.GetBytes(answer + "\n"));
            await output.FlushAsync();
            return AnsweredExitCode;
        }
        catch (Exception exception) when (exception is IOException or TimeoutException or UnauthorizedAccessException or InvalidDataException)
        {
            return NotAnsweredExitCode;
        }
    }
}
