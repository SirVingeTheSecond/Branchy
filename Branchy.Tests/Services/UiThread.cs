using System.Threading.Channels;

namespace Branchy.Tests.Services;

/// <summary>
/// Runs a test body on one thread whose synchronization context runs every continuation on that thread.
/// The code of the app then runs one piece at a time as it does on the UI thread.
/// </summary>
public static class UiThread
{
    public static Task Run(Func<Task> body)
    {
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var context = new QueueContext();
            SynchronizationContext.SetSynchronizationContext(context);
            context.Post(async _ =>
            {
                try
                {
                    await body();
                    finished.SetResult();
                }
                catch (Exception exception)
                {
                    finished.SetException(exception);
                }
                finally
                {
                    context.Complete();
                }
            }, null);
            context.RunUntilComplete();
        })
        {
            IsBackground = true
        };
        thread.Start();
        return finished.Task;
    }

    // A continuation posted after the body finished is dropped.
    private class QueueContext : SynchronizationContext
    {
        private readonly Channel<(SendOrPostCallback Callback, object? State)> _queue = Channel.CreateUnbounded<(SendOrPostCallback, object?)>();

        public override void Post(SendOrPostCallback callback, object? state) => _queue.Writer.TryWrite((callback, state));

        public override void Send(SendOrPostCallback callback, object? state) => throw new NotSupportedException("The test thread runs only posted work.");

        public void Complete() => _queue.Writer.TryComplete();

        public void RunUntilComplete()
        {
            while (_queue.Reader.WaitToReadAsync().AsTask().GetAwaiter().GetResult())
            {
                while (_queue.Reader.TryRead(out var work))
                {
                    work.Callback(work.State);
                }
            }
        }
    }
}
