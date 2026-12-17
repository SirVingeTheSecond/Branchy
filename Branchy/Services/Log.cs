namespace Branchy.Services;

/// <summary>
/// Appends warnings and failures to one file a day in the logs folder.
/// It writes nothing until <see cref="Start"/> names the folder.
/// </summary>
public static class Log
{
    private const string FileNamePrefix = "branchy";

    // The askpass server logs from the thread pool while the UI thread can log too.
    private static readonly Lock WriteLock = new();

    private static string? _logsFolder;

    public static void Start(string logsFolder)
    {
        Directory.CreateDirectory(logsFolder);
        _logsFolder = logsFolder;
    }

    public static void Warning(string message) => Write("WARN", message);

    public static void Error(string message, Exception exception) => Write("ERROR", $"{message} | {exception}");

    private static void Write(string level, string message)
    {
        if (_logsFolder is null)
        {
            return;
        }

        var now = DateTime.Now;
        var path = Path.Combine(_logsFolder, $"{FileNamePrefix}-{now:yyyy-MM-dd}.log");
        lock (WriteLock)
        {
            try
            {
                File.AppendAllText(path, $"[{now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message}{Environment.NewLine}");
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // The log has nowhere else to report its own failure.
            }
        }
    }
}
