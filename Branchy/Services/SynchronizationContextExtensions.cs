namespace Branchy.Services;

internal static class SynchronizationContextExtensions
{
    /// <summary>
    /// Runs the action on the context, or at once on this thread when there is no context.
    /// In the app the context is the UI thread.
    /// Tests have none.
    /// </summary>
    public static void PostOrRun(this SynchronizationContext? context, Action action)
    {
        if (context is null)
        {
            action();
        }
        else
        {
            context.Post(_ => action(), null);
        }
    }
}
