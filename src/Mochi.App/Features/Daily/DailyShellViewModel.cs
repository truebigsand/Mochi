using CommunityToolkit.Mvvm.ComponentModel;
using Mochi.App.Services;
using Mochi.Core.Domain;
using Mochi.Core.Storage;

namespace Mochi.App.Features.Daily;

public sealed class DailyShellViewModel(AppHost host) : ObservableObject
{
    private string _activeSection = "chat";
    private string _searchQuery = "";
    private string? _activeConversationId;
    private int _capturesCount;
    private int _notesCount;
    private int _openTodosCount;

    public string ActiveSection
    {
        get => _activeSection;
        set
        {
            if (SetProperty(ref _activeSection, value))
            {
                host.Settings.Set(SettingKeys.DailySection, value);
            }
        }
    }

    public string SearchQuery
    {
        get => _searchQuery;
        set => SetProperty(ref _searchQuery, value);
    }

    public string? ActiveConversationId
    {
        get => _activeConversationId;
        set
        {
            if (SetProperty(ref _activeConversationId, value) && value is not null)
            {
                host.Settings.Set(SettingKeys.LastDailyConversation, value);
            }
        }
    }

    public int CapturesCount
    {
        get => _capturesCount;
        private set => SetProperty(ref _capturesCount, value);
    }

    public int NotesCount
    {
        get => _notesCount;
        private set => SetProperty(ref _notesCount, value);
    }

    public int OpenTodosCount
    {
        get => _openTodosCount;
        private set => SetProperty(ref _openTodosCount, value);
    }

    public void RefreshCounts()
    {
        CapturesCount = host.Captures.Count();
        NotesCount = host.Notes.Count();
        OpenTodosCount = host.Todos.Count(TodoStatuses.Open);
    }

    public List<Conversation> ListConversations()
    {
        var query = SearchQuery.Trim();
        var all = query.Length == 0
            ? host.Conversations.List(AppMode.Daily)
            : host.Conversations.Search(query).Where(c => c.Mode == AppMode.Daily).ToList();
        return all;
    }

    public Conversation CreateConversation(string? title = null)
    {
        var conv = host.Conversations.Create(title ?? "新对话", AppMode.Daily, ConversationOrigin.Main);
        ActiveConversationId = conv.Id;
        return conv;
    }

    public Conversation EnsureActiveConversation()
    {
        if (ActiveConversationId is not null && host.Conversations.Get(ActiveConversationId) is { } existing)
        {
            return existing;
        }

        var saved = host.Settings.Get<string?>(SettingKeys.LastDailyConversation, null);
        if (!string.IsNullOrWhiteSpace(saved) && host.Conversations.Get(saved) is { Mode: AppMode.Daily } last)
        {
            ActiveConversationId = last.Id;
            return last;
        }

        var first = host.Conversations.List(AppMode.Daily).FirstOrDefault();
        if (first is not null)
        {
            ActiveConversationId = first.Id;
            return first;
        }

        return CreateConversation();
    }

    public string GetModelStatusLabel() => host.GetDefaultProviderLabel() ?? "未配置模型";
}
