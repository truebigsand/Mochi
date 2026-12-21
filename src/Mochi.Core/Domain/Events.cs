using Microsoft.Agents.AI;
using Microsoft.Extensions.Logging;

namespace Mochi.Core.Domain;

public abstract record AppEvent;

public sealed record ConversationChangedEvent(Conversation Conversation) : AppEvent;
public sealed record ConversationDeletedEvent(string ConversationId) : AppEvent;
public sealed record ConversationResetEvent(string ConversationId) : AppEvent;
public sealed record MessageUpsertedEvent(MessageEntry Message) : AppEvent;
public sealed record HarnessStateEvent(string ConversationId, string Mode, IReadOnlyList<TodoItem> Todos) : AppEvent;
public sealed record DataChangedEvent(string Kind) : AppEvent;
public sealed record AuditChangedEvent(string ConversationId) : AppEvent;

public sealed record HarnessState(string Mode, IReadOnlyList<TodoItem> Todos);

public sealed class AppEventBus(ILogger<AppEventBus>? logger = null)
{
    public event Action<AppEvent>? Published;

    public IDisposable Subscribe<T>(Action<T> handler) where T : AppEvent
    {
        void Wrapper(AppEvent ev)
        {
            if (ev is T typed)
            {
                handler(typed);
            }
        }

        Published += Wrapper;
        return new Subscription(() => Published -= Wrapper);
    }

    public void Publish(AppEvent appEvent)
    {
        var handlers = Published;
        if (handlers is null)
        {
            return;
        }

        foreach (var entry in handlers.GetInvocationList())
        {
            try
            {
                ((Action<AppEvent>)entry)(appEvent);
            }
            catch (Exception ex)
            {
                // 隔离单个订阅方异常，避免中断后续状态更新。
                logger?.LogError(ex, "事件订阅方处理 {EventType} 失败。", appEvent.GetType().Name);
            }
        }
    }

    private sealed class Subscription(Action dispose) : IDisposable
    {
        private Action? _dispose = dispose;

        public void Dispose() => Interlocked.Exchange(ref _dispose, null)?.Invoke();
    }
}
