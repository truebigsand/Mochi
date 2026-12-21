using Microsoft.UI.Dispatching;
using Mochi.App.Abstractions;

namespace Mochi.App.Platform;

public sealed class WinUiDispatcher : IUiDispatcher
{
    private DispatcherQueue? _queue;

    public WinUiDispatcher()
    {
        _queue = DispatcherQueue.GetForCurrentThread();
    }

    public void Attach(DispatcherQueue queue) => _queue = queue;

    public bool HasThreadAccess => _queue?.HasThreadAccess ?? true;

    public bool TryEnqueue(Action action)
    {
        var queue = _queue;
        if (queue is null)
        {
            action();
            return true;
        }

        if (queue.HasThreadAccess)
        {
            action();
            return true;
        }

        return queue.TryEnqueue(() => action());
    }

    public Task EnqueueAsync(Func<Task> action)
    {
        var queue = _queue;
        if (queue is null || queue.HasThreadAccess)
        {
            return action();
        }

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!queue.TryEnqueue(async () =>
        {
            try
            {
                await action().ConfigureAwait(true);
                tcs.TrySetResult();
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        }))
        {
            tcs.TrySetCanceled();
        }

        return tcs.Task;
    }
}
