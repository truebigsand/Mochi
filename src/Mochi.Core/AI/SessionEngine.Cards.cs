using System.Text.Json;
using Mochi.Core.Domain;

namespace Mochi.Core.AI;

public sealed partial class SessionEngine
{
    private async Task<string> RequestCardAsync(string conversationId, string title, string questionsJson, CancellationToken cancellationToken)
    {
        if (!_currentAssistants.TryGetValue(conversationId, out var assistant))
        {
            throw new InvalidOperationException("当前没有进行中的回合，无法展示卡片。");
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
        var pending = new PendingCard(conversationId, assistant, block);
        _pendingCards[requestId] = pending;

        lock (GetMessageLock(assistant.Id))
        {
            assistant.Blocks.Add(block);
            conversations.UpdateMessage(assistant);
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

    public Task AnswerCardAsync(string conversationId, string requestId, string answerJson)
    {
        if (string.IsNullOrWhiteSpace(requestId) || !_pendingCards.TryGetValue(requestId, out var pending))
        {
            throw new InvalidOperationException("卡片不存在或已处理。");
        }

        if (pending.ConversationId != conversationId)
        {
            throw new InvalidOperationException("卡片不属于当前对话。");
        }

        if (!IsValidCardAnswerJson(answerJson))
        {
            throw new ArgumentException("卡片答案格式无效。", nameof(answerJson));
        }

        if (!pending.Completion.TrySetResult(answerJson))
        {
            throw new InvalidOperationException("卡片已处理。");
        }

        lock (GetMessageLock(pending.Assistant.Id))
        {
            pending.Block.Decision = "answered";
            pending.Block.Result = answerJson;
            pending.Block.Status = "done";
            conversations.UpdateMessage(pending.Assistant);
            PublishMessage(pending.Assistant);
        }

        return Task.CompletedTask;
    }

    public Task CancelCardAsync(string conversationId, string requestId)
    {
        if (string.IsNullOrWhiteSpace(requestId) || !_pendingCards.TryGetValue(requestId, out var pending))
        {
            return Task.CompletedTask;
        }

        if (pending.ConversationId != conversationId)
        {
            throw new InvalidOperationException("卡片不属于当前对话。");
        }

        var answer = CardSpecCodec.SerializeAnswers([]);
        if (!pending.Completion.TrySetResult(answer))
        {
            return Task.CompletedTask;
        }

        lock (GetMessageLock(pending.Assistant.Id))
        {
            pending.Block.Decision = "cancelled";
            pending.Block.Result = answer;
            pending.Block.Status = "done";
            conversations.UpdateMessage(pending.Assistant);
            PublishMessage(pending.Assistant);
        }

        return Task.CompletedTask;
    }

    private static bool IsValidCardAnswerJson(string answerJson)
    {
        if (string.IsNullOrWhiteSpace(answerJson))
        {
            return false;
        }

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

    private void ExpirePendingCards(MessageEntry assistant)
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

    private sealed class PendingCard(string conversationId, MessageEntry assistant, MessageBlock block)
    {
        public string ConversationId { get; } = conversationId;
        public MessageEntry Assistant { get; } = assistant;
        public MessageBlock Block { get; } = block;
        public TaskCompletionSource<string> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
