using CommunityToolkit.Mvvm.ComponentModel;
using Mochi.App.Common;
using Mochi.Core.Domain;
using Mochi.Core.Storage;
using Mochi.Core.Storage.Repositories;

namespace Mochi.App.Features.Shared;

public abstract partial class ConversationShellViewModelBase(
    ConversationRepository conversations,
    SettingsRepository settings) : ViewModelBase
{
    [ObservableProperty]
    private string _searchQuery = "";

    [ObservableProperty]
    private string? _activeConversationId;

    protected ConversationRepository Conversations { get; } = conversations;
    protected SettingsRepository Settings { get; } = settings;

    protected abstract AppMode Mode { get; }
    protected abstract string LastConversationSettingKey { get; }

    partial void OnActiveConversationIdChanged(string? value)
    {
        if (value is not null)
        {
            Settings.Set(LastConversationSettingKey, value);
        }
    }

    public abstract List<Conversation> ListConversations();
    public abstract Conversation CreateConversation(string? title = null);
    public abstract Conversation EnsureActiveConversation();

    public void RenameConversation(Conversation conversation, string newTitle)
        => Conversations.Update(conversation with { Title = newTitle, UpdatedAt = SqliteUtil.NowMs() });

    public void TogglePin(Conversation conversation)
        => Conversations.Update(conversation with { Pinned = !conversation.Pinned, UpdatedAt = SqliteUtil.NowMs() });
}
