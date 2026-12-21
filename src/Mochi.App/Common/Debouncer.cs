using System.Diagnostics;
using Mochi.App.Abstractions;

namespace Mochi.App.Common;

public sealed class Debouncer(TimeSpan delay, IUiDispatcher? dispatcher = null) : IDisposable
{
    private readonly object _gate = new();
    private CancellationTokenSource? _cts;
    private bool _disposed;

    public Debouncer(int milliseconds, IUiDispatcher? dispatcher = null)
        : this(TimeSpan.FromMilliseconds(milliseconds), dispatcher)
    {
    }

    public void Schedule(Action action)
    {
        CancellationTokenSource cts;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            var previous = _cts;
            cts = new CancellationTokenSource();
            _cts = cts;
            if (previous is not null)
            {
                previous.Cancel();
                previous.Dispose();
            }
        }

        var token = cts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delay, token).ConfigureAwait(false);
                lock (_gate)
                {
                    if (token.IsCancellationRequested || _disposed)
                    {
                        return;
                    }
                }

                if (dispatcher is null || dispatcher.HasThreadAccess)
                {
                    try
                    {
                        action();
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"Debouncer action failed: {ex.Message}");
                    }
                }
                else
                {
                    dispatcher.TryEnqueue(() =>
                    {
                        lock (_gate)
                        {
                            if (token.IsCancellationRequested || _disposed)
                            {
                                return;
                            }
                        }

                        action();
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
        CancellationTokenSource? previous;
        lock (_gate)
        {
            previous = _cts;
            _cts = null;
        }

        if (previous is not null)
        {
            previous.Cancel();
            previous.Dispose();
        }
    }

    public void Dispose()
    {
        CancellationTokenSource? previous;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            previous = _cts;
            _cts = null;
        }

        if (previous is not null)
        {
            previous.Cancel();
            previous.Dispose();
        }
    }
}
