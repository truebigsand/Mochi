using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Mochi.App.Abstractions;
using Mochi.App.Features.Shared;
using Mochi.Core.Domain;
using Mochi.Core.Sessions;
using Mochi.Core.Storage;
using Mochi.Core.Storage.Repositories;

namespace Mochi.App.Features.Daily;

public sealed partial class DailyShellViewModel : ConversationShellViewModelBase
{
    private readonly CaptureRepository _captures;
    private readonly NoteRepository _notes;
    private readonly TodoRepository _todos;
    private readonly ProviderRepository _providers;
    private readonly SessionEngine _sessions;
    private readonly AppEventBus _events;
    private readonly IUiDispatcher _dispatcher;

    [ObservableProperty]
    private string _activeSection = "chat";

    [ObservableProperty]
    private int _capturesCount;

    [ObservableProperty]
    private int _notesCount;

    [ObservableProperty]
    private int _openTodosCount;

    [ObservableProperty]
    private string _modelStatusLabel = "未配置模型（点击设置）";

    [ObservableProperty]
    private bool _hasProvider;

    [ObservableProperty]
    private bool _canCreateNewChat = true;

    public DailyShellViewModel(
        ConversationRepository conversations,
        SettingsRepository settings,
        CaptureRepository captures,
        NoteRepository notes,
        TodoRepository todos,
        ProviderRepository providers,
        SessionEngine sessions,
        AppEventBus events,
        IUiDispatcher dispatcher)
        : base(conversations, settings)
    {
        _captures = captures;
        _notes = notes;
        _todos = todos;
        _providers = providers;
        _sessions = sessions;
        _events = events;
        _dispatcher = dispatcher;

        Track(_events.Subscribe<ConversationChangedEvent>(OnConversationListEvent));
        Track(_events.Subscribe<ConversationDeletedEvent>(OnConversationDeleted));
        Track(_events.Subscribe<MessageUpsertedEvent>(OnMessageUpserted));
        Track(_events.Subscribe<DataChangedEvent>(OnDataChanged));
    }

    public event Action? ModelStatusChanged;
    public event Action? ConversationsReloaded;

    public ObservableCollection<Conversation> ConversationsList { get; } = [];

    protected override AppMode Mode => AppMode.Daily;
    protected override string LastConversationSettingKey => SettingKeys.LastDailyConversation;

    partial void OnActiveSectionChanged(string value)
    {
        Settings.Set(SettingKeys.DailySection, value);
        UpdateCanCreateNewChat();
    }

    public void RefreshCounts(string? kind = null)
    {
        if (kind is null or "captures")
        {
            CapturesCount = _captures.Count();
        }

        if (kind is null or "notes")
        {
            NotesCount = _notes.Count();
        }

        if (kind is null or "todos")
        {
            OpenTodosCount = _todos.Count(TodoStatuses.Open);
        }
    }

    public void RefreshModelStatus()
    {
        var profile = _providers.GetDefault() ?? _providers.List().FirstOrDefault();
        HasProvider = profile is not null;
        ModelStatusLabel = profile is null ? "未配置模型（点击设置）" : $"{profile.Name} · {profile.Model}";
        ModelStatusChanged?.Invoke();
    }

    public override List<Conversation> ListConversations()
    {
        var query = SearchQuery.Trim();
        return query.Length == 0
            ? Conversations.List(AppMode.Daily)
            : Conversations.Search(query).Where(c => c.Mode == AppMode.Daily).ToList();
    }

    public void ReloadConversations()
    {
        var items = ListConversations();
        ConversationsList.Clear();
        foreach (var item in items)
        {
            ConversationsList.Add(item);
        }

        ConversationsReloaded?.Invoke();
    }

    public override Conversation CreateConversation(string? title = null)
    {
        var conv = Conversations.Create(title ?? "新对话", AppMode.Daily, ConversationOrigin.Main);
        ActiveConversationId = conv.Id;
        UpdateCanCreateNewChat();
        return conv;
    }

    public override Conversation EnsureActiveConversation()
    {
        if (ActiveConversationId is not null && Conversations.Get(ActiveConversationId) is { } existing)
        {
            return existing;
        }

        var saved = Settings.Get<string?>(SettingKeys.LastDailyConversation, null);
        if (!string.IsNullOrWhiteSpace(saved) && Conversations.Get(saved) is { Mode: AppMode.Daily } last)
        {
            ActiveConversationId = last.Id;
            return last;
        }

        var first = Conversations.List(AppMode.Daily).FirstOrDefault();
        if (first is not null)
        {
            ActiveConversationId = first.Id;
            return first;
        }

        return CreateConversation();
    }

    public bool IsActiveConversationEmpty()
        => ActiveConversationId is { } activeId
           && Conversations.Get(activeId) is not null
           && Conversations.GetMessages(activeId).Count == 0;

    public void UpdateCanCreateNewChat()
    {
        var disable = ActiveSection == "chat" && IsActiveConversationEmpty();
        CanCreateNewChat = !disable;
    }

    public void DeleteConversation(string conversationId)
    {
        _sessions.ForgetConversation(conversationId);
        Conversations.Delete(conversationId);
        _events.Publish(new ConversationDeletedEvent(conversationId));
        if (ActiveConversationId == conversationId)
        {
            ActiveConversationId = null;
        }
    }

    public void RenameAndPublish(Conversation conv, string newTitle)
    {
        var updated = conv with { Title = newTitle, UpdatedAt = SqliteUtil.NowMs() };
        Conversations.Update(updated);
        _events.Publish(new ConversationChangedEvent(updated));
    }

    public void TogglePinAndPublish(Conversation conv)
    {
        var updated = conv with { Pinned = !conv.Pinned, UpdatedAt = SqliteUtil.NowMs() };
        Conversations.Update(updated);
        _events.Publish(new ConversationChangedEvent(updated));
    }

    public string ExportMarkdown(Conversation conv)
        => SessionExporter.ToMarkdown(conv, Conversations.GetMessages(conv.Id));

    private void OnConversationListEvent(ConversationChangedEvent ev)
    {
        if (ev.Conversation.Mode != AppMode.Daily)
        {
            return;
        }

        _dispatcher.TryEnqueue(() =>
        {
            ReloadConversations();
            UpdateCanCreateNewChat();
        });
    }

    private void OnConversationDeleted(ConversationDeletedEvent ev)
    {
        _dispatcher.TryEnqueue(() =>
        {
            ReloadConversations();
            UpdateCanCreateNewChat();
        });
    }

    private void OnMessageUpserted(MessageUpsertedEvent ev)
    {
        if (ev.Message.ConversationId != ActiveConversationId)
        {
            return;
        }

        _dispatcher.TryEnqueue(UpdateCanCreateNewChat);
    }

    private void OnDataChanged(DataChangedEvent ev)
    {
        if (ev.Kind == "providers")
        {
            _dispatcher.TryEnqueue(RefreshModelStatus);
        }
        else if (ev.Kind is "captures" or "notes" or "todos")
        {
            _dispatcher.TryEnqueue(() => RefreshCounts(ev.Kind));
        }
    }
}
