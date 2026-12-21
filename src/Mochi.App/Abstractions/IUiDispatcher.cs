namespace Mochi.App.Abstractions;

public interface IUiDispatcher
{
    bool HasThreadAccess { get; }
    bool TryEnqueue(Action action);
    Task EnqueueAsync(Func<Task> action);
}
