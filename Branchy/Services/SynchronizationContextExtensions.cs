namespace Branchy.Services;

internal static class SynchronizationContextExtensions
{
    /// <summary>
    /// Posts the action to the context, also when this thread runs the context.
    /// Without a context it runs the action at once on this thread.
    /// In the app and in the headless tests the context is the UI thread.
    /// The other tests have none.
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
