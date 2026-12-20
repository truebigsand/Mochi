using System.Text.Json;
using Mochi.Core.Data;

namespace Mochi.Core.Agent;

public sealed partial class ChatRunner
{
    private async Task<string> RequestCardAsync(string sessionId, string title, string questionsJson, CancellationToken cancellationToken)
    {
        if (!_currentAssistants.TryGetValue(sessionId, out var assistant))
        {
            throw new InvalidOperationException("当前没有进行中的回合，无法显示卡片");
        }

        var requestId = NewId();
        var block = new MessageBlock
        {
            Kind = BlockKind.Card,
            RequestId = requestId,
            Text = title,
            CardJson = questionsJson,
            Decision = "pending",
            Status = "pending",
        };
        var pending = new PendingCard(sessionId, assistant, block);
        _pendingCards[requestId] = pending;
        lock (GetMessageLock(assistant.Id))
        {
            assistant.Blocks.Add(block);
            sessions.UpdateMessage(assistant);
            PublishMessage(assistant);
        }

        using var registration = cancellationToken.Register(() => pending.Completion.TrySetCanceled(cancellationToken));
        try
        {
            return await pending.Completion.Task.ConfigureAwait(false);
        }
        finally
        {
            _pendingCards.TryRemove(requestId, out _);
        }
    }

    public Task AnswerCardAsync(string sessionId, string requestId, string answerJson, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(requestId) || !_pendingCards.TryGetValue(requestId, out var pending))
        {
            throw new InvalidOperationException("卡片不存在或已经处理");
        }

        if (pending.SessionId != sessionId)
        {
            throw new InvalidOperationException("卡片不属于当前会话");
        }

        if (string.IsNullOrWhiteSpace(answerJson))
        {
            throw new ArgumentException("卡片答案不能为空", nameof(answerJson));
        }

        if (!IsValidCardAnswerJson(answerJson))
        {
            throw new ArgumentException("卡片答案格式无效", nameof(answerJson));
        }

        if (!pending.Completion.TrySetResult(answerJson))
        {
            throw new InvalidOperationException("卡片已经处理");
        }

        lock (GetMessageLock(pending.Assistant.Id))
        {
            pending.Block.Decision = "answered";
            pending.Block.Result = answerJson;
            pending.Block.Status = "done";
            sessions.UpdateMessage(pending.Assistant);
            PublishMessage(pending.Assistant);
        }

        return Task.CompletedTask;
    }

    private static bool IsValidCardAnswerJson(string answerJson)
    {
        try
        {
            using var document = JsonDocument.Parse(answerJson);
            return document.RootElement.ValueKind == JsonValueKind.Object
                   && document.RootElement.TryGetProperty("answers", out var answers)
                   && answers.ValueKind == JsonValueKind.Array;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private void ExpirePendingCards(MessageRecord assistant)
    {
        lock (GetMessageLock(assistant.Id))
        {
            foreach (var block in assistant.Blocks.Where(item => item.Kind == BlockKind.Card && item.Decision == "pending"))
            {
                block.Decision = "expired";
                block.Status = "done";
            }
        }
    }

    private sealed class PendingCard(string sessionId, MessageRecord assistant, MessageBlock block)
    {
        public string SessionId { get; } = sessionId;
        public MessageRecord Assistant { get; } = assistant;
        public MessageBlock Block { get; } = block;
        public TaskCompletionSource<string> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
