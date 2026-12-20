using Microsoft.Agents.AI;
using Mochi.Core.Data;

namespace Mochi.Core.Agent;

public abstract record SessionEvent(string SessionId);

public sealed record SessionChangedEvent(SessionRecord Session) : SessionEvent(Session.Id);

public sealed record MessageUpsertedEvent(MessageRecord Message) : SessionEvent(Message.SessionId);

public sealed record SessionDeletedEvent(string SessionId) : SessionEvent(SessionId);

public sealed record SessionResetEvent(string SessionId) : SessionEvent(SessionId);

public sealed record HarnessStateChangedEvent(string SessionId, string Mode, IReadOnlyList<TodoItem> Todos) : SessionEvent(SessionId);

public sealed class SessionEventBus
{
    public event Action<SessionEvent>? Published;

    public void Publish(SessionEvent sessionEvent)
    {
        var handlers = Published;
        if (handlers is null)
        {
            return;
        }

        foreach (var handler in handlers.GetInvocationList().Cast<Action<SessionEvent>>())
        {
            try
            {
                handler(sessionEvent);
            }
            catch
            {
                // 隔离单个订阅者异常，避免影响其他视图或中断当前回合。
            }
        }
    }
}
