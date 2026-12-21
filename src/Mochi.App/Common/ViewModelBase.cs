using CommunityToolkit.Mvvm.ComponentModel;

namespace Mochi.App.Common;

public abstract class ViewModelBase : ObservableObject, IDisposable
{
    private readonly List<IDisposable> _disposables = [];
    private bool _disposed;

    protected T Track<T>(T disposable) where T : IDisposable
    {
        _disposables.Add(disposable);
        return disposable;
    }

    public virtual void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        for (var i = _disposables.Count - 1; i >= 0; i--)
        {
            _disposables[i].Dispose();
        }

        _disposables.Clear();
    }
}
