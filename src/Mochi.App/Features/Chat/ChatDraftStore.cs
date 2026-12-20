using Mochi.Core.Domain;

namespace Mochi.App.Features.Chat;

public sealed class ChatDraftStore
{
    private readonly Dictionary<string, DraftState> _drafts = new(StringComparer.Ordinal);

    public DraftState Get(string conversationId)
    {
        if (!_drafts.TryGetValue(conversationId, out var state))
        {
            state = new DraftState();
            _drafts[conversationId] = state;
        }

        return state;
    }

    public void SaveText(string conversationId, string text) => Get(conversationId).Text = text;

    public void Clear(string conversationId) => _drafts.Remove(conversationId);

    public sealed class DraftState
    {
        public string Text { get; set; } = "";
        public List<MessageReference> References { get; } = [];
        public List<AttachmentInput> Attachments { get; } = [];
    }
}
