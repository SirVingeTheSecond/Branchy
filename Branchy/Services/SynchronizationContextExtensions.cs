namespace Branchy.Services;

public static class SynchronizationContextExtensions
{
    /// <summary>
    /// Posts the action to the context, also when this thread runs the context.
    /// Without a context it runs the action at once on this thread.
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
