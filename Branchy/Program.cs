using Avalonia;
using Branchy.Services;

namespace Branchy;

internal sealed class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Git and ssh start Branchy as their askpass program with the prompt as the only argument.
        if (Environment.GetEnvironmentVariable(AskpassServer.PipeVariable) is { } pipeName && args.Length == 1)
        {
            using var output = Console.OpenStandardOutput();
            return AskpassClient.RunAsync(pipeName, args[0], output).GetAwaiter().GetResult();
        }

        return BuildAvaloniaApp()
            .StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
    }
}
