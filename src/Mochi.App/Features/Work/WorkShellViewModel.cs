using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Mochi.App.Abstractions;
using Mochi.App.Features.Shared;
using Mochi.Core.Domain;
using Mochi.Core.Sessions;
using Mochi.Core.Storage;
using Mochi.Core.Storage.Repositories;

namespace Mochi.App.Features.Work;

public sealed partial class WorkShellViewModel : ConversationShellViewModelBase
{
    private readonly WorkspaceRepository _workspaces;
    private readonly ProviderRepository _providers;
    private readonly SessionEngine _sessions;
    private readonly AppEventBus _events;
    private readonly IUiDispatcher _dispatcher;
    private bool _loadingPreferences;

    [ObservableProperty]
    private string? _activeWorkspaceId;

    [ObservableProperty]
    private string _rightTab = "files";

    [ObservableProperty]
    private bool _rightPanelOpen = true;

    [ObservableProperty]
    private double _rightPanelWidth = 360;

    [ObservableProperty]
    private string _modelStatusLabel = "未配置模型（点击设置）";

    [ObservableProperty]
    private bool _hasProvider;

    [ObservableProperty]
    private bool _canCreateNewChat = true;

    public WorkShellViewModel(
        ConversationRepository conversations,
        SettingsRepository settings,
        WorkspaceRepository workspaces,
        ProviderRepository providers,
        SessionEngine sessions,
        AppEventBus events,
        IUiDispatcher dispatcher)
        : base(conversations, settings)
    {
        _workspaces = workspaces;
        _providers = providers;
        _sessions = sessions;
        _events = events;
        _dispatcher = dispatcher;

        Track(_events.Subscribe<ConversationChangedEvent>(OnConversationChanged));
        Track(_events.Subscribe<ConversationDeletedEvent>(OnConversationDeleted));
        Track(_events.Subscribe<MessageUpsertedEvent>(OnMessageUpserted));
        Track(_events.Subscribe<DataChangedEvent>(OnDataChanged));
    }

    public event Action? ModelStatusChanged;
    public event Action? ConversationsReloaded;

    public ObservableCollection<Conversation> ConversationsList { get; } = [];

    protected override AppMode Mode => AppMode.Work;
    protected override string LastConversationSettingKey => SettingKeys.LastWorkConversation;

    partial void OnActiveWorkspaceIdChanged(string? value)
    {
        if (!_loadingPreferences) Settings.Set(SettingKeys.ActiveWorkspaceId, value ?? "");
    }

    partial void OnRightTabChanged(string value)
    {
        if (!_loadingPreferences) Settings.Set(SettingKeys.WorkRightPanel, value);
    }

    partial void OnRightPanelOpenChanged(bool value)
    {
        if (!_loadingPreferences) Settings.Set(SettingKeys.WorkRightPanelOpen, value);
    }

    partial void OnRightPanelWidthChanged(double value)
    {
        if (_loadingPreferences) return;
        var clamped = Math.Clamp(value, 280, 620);
        if (Math.Abs(clamped - value) > 0.01)
        {
            RightPanelWidth = clamped;
            return;
        }

        Settings.Set(SettingKeys.WorkRightPanelWidth, clamped);
    }

    public void LoadPreferences()
    {
        _loadingPreferences = true;
        try
        {
            var savedWs = Settings.Get<string?>(SettingKeys.ActiveWorkspaceId, null);
            ActiveWorkspaceId = string.IsNullOrWhiteSpace(savedWs) ? null : savedWs;
            RightTab = Settings.Get(SettingKeys.WorkRightPanel, "files");
            RightPanelOpen = Settings.Get(SettingKeys.WorkRightPanelOpen, true);
            RightPanelWidth = Math.Clamp(Settings.Get(SettingKeys.WorkRightPanelWidth, 360.0), 280, 620);
        }
        finally
        {
            _loadingPreferences = false;
        }
    }

    public List<Workspace> ListWorkspaces() => _workspaces.List();

    public Workspace AddWorkspace(string folder)
    {
        var name = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar));
        var created = _workspaces.Add(string.IsNullOrWhiteSpace(name) ? folder : name, folder);
        ActiveWorkspaceId = created.Id;
        return created;
    }

    public string GetWorkingRoot()
    {
        if (ActiveWorkspaceId is not null && _workspaces.Get(ActiveWorkspaceId) is { } ws)
        {
            return ws.RootPath;
        }

        return Settings.GetDefaultWorkingDirectory();
    }

    public override List<Conversation> ListConversations()
    {
        var query = SearchQuery.Trim();
        if (query.Length == 0)
        {
            return Conversations.List(AppMode.Work, ActiveWorkspaceId, includeAllWorkspaces: ActiveWorkspaceId is null);
        }

        return Conversations.Search(query)
            .Where(c => c.Mode == AppMode.Work && (ActiveWorkspaceId is null || c.WorkspaceId == ActiveWorkspaceId))
            .ToList();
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

    public void RefreshModelStatus()
    {
        var profile = _providers.GetDefault() ?? _providers.List().FirstOrDefault();
        HasProvider = profile is not null;
        ModelStatusLabel = profile is null ? "未配置模型（点击设置）" : $"{profile.Name} · {profile.Model}";
        ModelStatusChanged?.Invoke();
    }

    public override Conversation CreateConversation(string? title = null)
    {
        var conv = Conversations.Create(title ?? "新对话", AppMode.Work, ConversationOrigin.Main, ActiveWorkspaceId);
        ActiveConversationId = conv.Id;
        UpdateCanCreateNewChat();
        return conv;
    }

    public override Conversation EnsureActiveConversation()
    {
        if (ActiveConversationId is not null
            && Conversations.Get(ActiveConversationId) is { Mode: AppMode.Work } existing
            && (ActiveWorkspaceId is null || existing.WorkspaceId == ActiveWorkspaceId))
        {
            return existing;
        }

        var saved = Settings.Get<string?>(SettingKeys.LastWorkConversation, null);
        if (!string.IsNullOrWhiteSpace(saved)
            && Conversations.Get(saved) is { Mode: AppMode.Work } last
            && (ActiveWorkspaceId is null || last.WorkspaceId == ActiveWorkspaceId))
        {
            ActiveConversationId = last.Id;
            return last;
        }

        var first = Conversations.List(AppMode.Work, ActiveWorkspaceId, includeAllWorkspaces: ActiveWorkspaceId is null).FirstOrDefault();
        if (first is not null)
        {
            ActiveConversationId = first.Id;
            return first;
        }

        return CreateConversation();
    }

    public Conversation SwitchWorkspaceAndEnsureConversation(string? workspaceId)
    {
        ActiveWorkspaceId = workspaceId;
        ReloadConversations();
        return EnsureActiveConversation();
    }

    public bool IsActiveConversationEmptyInCurrentWorkspace()
    {
        if (ActiveConversationId is not { } activeId)
        {
            return false;
        }

        var conv = Conversations.Get(activeId);
        return conv is not null
               && conv.WorkspaceId == ActiveWorkspaceId
               && Conversations.GetMessages(activeId).Count == 0;
    }

    public void UpdateCanCreateNewChat()
        => CanCreateNewChat = !IsActiveConversationEmptyInCurrentWorkspace();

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

    private void OnConversationChanged(ConversationChangedEvent ev)
    {
        if (ev.Conversation.Mode != AppMode.Work)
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

        _dispatcher.TryEnqueue(() =>
        {
            // 有消息落库后可直接启用“新工作对话”，避免重复查询消息表。
            CanCreateNewChat = true;
        });
    }

    private void OnDataChanged(DataChangedEvent ev)
    {
        if (ev.Kind == "providers")
        {
            _dispatcher.TryEnqueue(RefreshModelStatus);
        }
    }
}
