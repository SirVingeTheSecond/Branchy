using System.Threading.Channels;

namespace Branchy.Services;

/// <summary>
/// Appends log lines to one file a day in the logs folder.
/// A background task writes the lines from a channel.
/// A caller on the UI thread therefore never waits for the disk.
/// </summary>
public sealed class FileLogService : ILogService, IDisposable
{
    private const string FileNamePrefix = "branchy";
    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(2);

    private readonly string _logsFolder;
    private readonly Channel<string> _lines = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Task _writer;

    public FileLogService(string logsFolder)
    {
        _logsFolder = logsFolder;
        Directory.CreateDirectory(logsFolder);
        // On the thread pool the writer never needs the UI thread that Dispose blocks while it waits.
        _writer = Task.Run(WriteLinesAsync);
    }

    public void Warning(string message) => Write("WARN", message);

    public void Error(string message, Exception exception) =>
        Write("ERROR", $"{message} | {exception.GetType().Name}: {exception.Message}");

    public void Dispose()
    {
        _lines.Writer.TryComplete();
        _writer.Wait(ShutdownTimeout);
    }

    private void Write(string level, string message) =>
        _lines.Writer.TryWrite($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message}");

    // Each wake-up appends every waiting line in one open of the file.
    private async Task WriteLinesAsync()
    {
        while (await _lines.Reader.WaitToReadAsync())
        {
            var path = Path.Combine(_logsFolder, $"{FileNamePrefix}-{DateTime.Now:yyyy-MM-dd}.log");

            try
            {
                await using var file = new StreamWriter(path, append: true);
                while (_lines.Reader.TryRead(out var line))
                {
                    await file.WriteLineAsync(line);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // The log has nowhere else to report its own failure.
                // The lines are dropped.
            }
        }
    }
}
