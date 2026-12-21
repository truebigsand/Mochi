using System.Text.Json;
using Mochi.Core.Domain;

namespace Mochi.Core.Sessions;

public sealed partial class SessionEngine
{
    private async Task<string> RequestCardAsync(string conversationId, string title, string questionsJson, CancellationToken cancellationToken)
    {
        if (!_ctx.CurrentAssistants.TryGetValue(conversationId, out var assistant))
        {
            throw new InvalidOperationException("当前没有进行中的回合，无法展示卡片。");
        }

        var requestId = SessionRuntimeContext.NewId();
        var block = new MessageBlock
        {
            Kind = BlockKind.Card,
            RequestId = requestId,
            Text = title,
            CardJson = questionsJson,
            Decision = "pending",
            Status = "pending",
        };
        var pending = new SessionRuntimeContext.PendingCard(conversationId, assistant, block);
        _ctx.PendingCards[requestId] = pending;

        lock (_ctx.GetMessageLock(assistant.Id))
        {
            assistant.Blocks.Add(block);
            _ctx.Conversations.UpdateMessage(assistant);
            _ctx.PublishMessage(assistant);
        }

        using var registration = cancellationToken.Register(() => pending.Completion.TrySetCanceled(cancellationToken));
        try
        {
            return await pending.Completion.Task.ConfigureAwait(false);
        }
        finally
        {
            _ctx.PendingCards.TryRemove(requestId, out _);
        }
    }

    public Task AnswerCardAsync(string conversationId, string requestId, string answerJson)
    {
        var pending = ValidatePendingCard(conversationId, requestId);
        if (!IsValidCardAnswerJson(answerJson, pending.Block.CardJson))
        {
            throw new ArgumentException("卡片答案格式无效。", nameof(answerJson));
        }

        CompleteCard(pending, "answered", answerJson, throwIfAlreadyHandled: true);
        return Task.CompletedTask;
    }

    public Task CancelCardAsync(string conversationId, string requestId)
    {
        if (string.IsNullOrWhiteSpace(requestId) || !_ctx.PendingCards.TryGetValue(requestId, out var pending))
        {
            return Task.CompletedTask;
        }

        if (pending.ConversationId != conversationId)
        {
            throw new InvalidOperationException("卡片不属于当前对话。");
        }

        CompleteCard(pending, "cancelled", CardSpecCodec.SerializeAnswers([]), throwIfAlreadyHandled: false);
        return Task.CompletedTask;
    }

    private SessionRuntimeContext.PendingCard ValidatePendingCard(string conversationId, string requestId)
    {
        if (string.IsNullOrWhiteSpace(requestId) || !_ctx.PendingCards.TryGetValue(requestId, out var pending))
        {
            throw new InvalidOperationException("卡片不存在或已处理。");
        }

        if (pending.ConversationId != conversationId)
        {
            throw new InvalidOperationException("卡片不属于当前对话。");
        }

        return pending;
    }

    private void CompleteCard(SessionRuntimeContext.PendingCard pending, string decision, string answerJson, bool throwIfAlreadyHandled)
    {
        // 先持消息锁写入最新状态并落库，再释放等待者，防止回合续体先完成后被旧 Streaming 对象覆写。
        bool transitioned;
        lock (_ctx.GetMessageLock(pending.Assistant.Id))
        {
            if (pending.Completion.Task.IsCompleted || pending.Block.Decision != "pending")
            {
                transitioned = false;
            }
            else
            {
                pending.Block.Decision = decision;
                pending.Block.Result = answerJson;
                pending.Block.Status = "done";

                var current = _ctx.CurrentAssistants.TryGetValue(pending.ConversationId, out var live) && live.Id == pending.Assistant.Id
                    ? live
                    : pending.Assistant;
                var latestInDb = _ctx.Conversations.GetMessages(pending.ConversationId).FirstOrDefault(m => m.Id == pending.Assistant.Id);
                var statusToKeep = latestInDb is not null && latestInDb.Status != MessageStatus.Streaming
                    ? latestInDb.Status
                    : current.Status;

                var updated = current with { Status = statusToKeep };
                _ctx.Conversations.UpdateMessage(updated);
                _ctx.PublishMessage(updated);
                transitioned = pending.Completion.TrySetResult(answerJson);
            }
        }

        if (!transitioned && throwIfAlreadyHandled)
        {
            throw new InvalidOperationException("卡片已处理。");
        }
    }

    private static bool IsValidCardAnswerJson(string answerJson, string? cardJson)
    {
        if (string.IsNullOrWhiteSpace(answerJson))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(answerJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("answers", out var answers)
                || answers.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            var answeredIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in answers.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object)
                {
                    return false;
                }

                if (!entry.TryGetProperty("questionId", out var idEl)
                    && !entry.TryGetProperty("id", out idEl))
                {
                    return false;
                }

                if (idEl.ValueKind != JsonValueKind.String)
                {
                    return false;
                }

                var qid = idEl.GetString();
                if (string.IsNullOrWhiteSpace(qid))
                {
                    return false;
                }

                var hasValue = entry.TryGetProperty("value", out var v) && v.ValueKind != JsonValueKind.Null;
                var hasValues = entry.TryGetProperty("values", out var vs) && vs.ValueKind == JsonValueKind.Array;
                if (hasValue || hasValues)
                {
                    var nonEmpty = hasValues
                        ? vs.EnumerateArray().Any(item => item.ValueKind == JsonValueKind.String
                            ? !string.IsNullOrWhiteSpace(item.GetString())
                            : item.ValueKind != JsonValueKind.Null)
                        : v.ValueKind != JsonValueKind.String || !string.IsNullOrWhiteSpace(v.GetString());
                    if (nonEmpty)
                    {
                        answeredIds.Add(qid);
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(cardJson))
            {
                var spec = CardSpecCodec.TryParse(cardJson);
                if (spec is not null)
                {
                    foreach (var q in spec.Questions.Where(q => q.Required && !string.IsNullOrWhiteSpace(q.Id)))
                    {
                        if (!answeredIds.Contains(q.Id!))
                        {
                            return false;
                        }
                    }
                }
            }

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private void ExpirePendingCards(MessageEntry assistant)
    {
        lock (_ctx.GetMessageLock(assistant.Id))
        {
            foreach (var block in assistant.Blocks.Where(item => item.Kind == BlockKind.Card && item.Decision == "pending"))
            {
                block.Decision = "expired";
                block.Status = "done";
            }
        }
    }
}
