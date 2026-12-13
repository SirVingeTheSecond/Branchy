namespace Branchy.Services;

public static class SynchronizationContextExtensions
{
    // Posts the action to the context also when this thread runs the context.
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
