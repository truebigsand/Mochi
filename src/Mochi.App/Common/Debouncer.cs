using Mochi.App.Abstractions;

namespace Mochi.App.Common;

public sealed class Debouncer(TimeSpan delay, IUiDispatcher? dispatcher = null) : IDisposable
{
    private CancellationTokenSource? _cts;
    private bool _disposed;

    public Debouncer(int milliseconds, IUiDispatcher? dispatcher = null)
        : this(TimeSpan.FromMilliseconds(milliseconds), dispatcher)
    {
    }

    public void Schedule(Action action)
    {
        if (_disposed)
        {
            return;
        }

        Cancel();
        var cts = new CancellationTokenSource();
        _cts = cts;
        var token = cts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delay, token).ConfigureAwait(false);
                if (token.IsCancellationRequested || _disposed)
                {
                    return;
                }

                if (dispatcher is null || dispatcher.HasThreadAccess)
                {
                    action();
                }
                else
                {
                    dispatcher.TryEnqueue(() =>
                    {
                        if (!token.IsCancellationRequested && !_disposed)
                        {
                            action();
                        }
                    });
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, CancellationToken.None);
    }

    public void Cancel()
    {
        var previous = Interlocked.Exchange(ref _cts, null);
        if (previous is not null)
        {
            previous.Cancel();
            previous.Dispose();
        }
    }

    public void Dispose()
    {
        _disposed = true;
        Cancel();
    }
}
