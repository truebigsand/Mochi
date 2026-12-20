using Microsoft.Agents.AI;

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

public sealed class AppEventBus
{
    public event Action<AppEvent>? Published;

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
            catch (Exception)
            {
                // 隔离单个订阅方异常，避免中断后续状态更新。
            }
        }
    }
}
