namespace Branchy.Services;

public static class Log
{
    private const string FileNamePrefix = "branchy";

    private static readonly TimeSpan MaxFileAge = TimeSpan.FromDays(30);

    // The askpass server logs from the thread pool while the UI thread can log too.
    private static readonly Lock WriteLock = new();

    private static string? _logsFolder;

    public static void Start(string logsFolder)
    {
        Directory.CreateDirectory(logsFolder);
        _logsFolder = logsFolder;
        DeleteOldFiles(logsFolder);
    }

    public static void Warning(string message) => Write("WARN", message);

    public static void Error(string message, Exception exception) => Write("ERROR", $"{message} | {exception}");

    private static void DeleteOldFiles(string logsFolder)
    {
        var oldestToKeep = DateTime.UtcNow - MaxFileAge;

        // The default options skip a folder that cannot be listed.
        var logs = Directory.EnumerateFiles(logsFolder, $"{FileNamePrefix}-*.log", new EnumerationOptions());
        foreach (var file in logs.Where(file => File.GetLastWriteTimeUtc(file) < oldestToKeep))
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // The next start tries again.
            }
        }
    }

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
