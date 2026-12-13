using System.IO.Pipes;
using System.Text;

namespace Branchy.Services;

public static class AskpassClient
{
    private const int AnsweredExitCode = 0;
    private const int NotAnsweredExitCode = 1;

    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);

    // Git treats any other exit code than 0 as no answer and fails.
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
