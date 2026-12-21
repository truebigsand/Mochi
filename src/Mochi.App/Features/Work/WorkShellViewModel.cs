using CommunityToolkit.Mvvm.ComponentModel;
using Mochi.App.Services;
using Mochi.Core.Domain;
using Mochi.Core.Storage;

namespace Mochi.App.Features.Work;

public sealed class WorkShellViewModel(AppHost host) : ObservableObject
{
    private string? _activeWorkspaceId;
    private string? _activeConversationId;
    private string _rightTab = "files";
    private bool _rightPanelOpen = true;
    private double _rightPanelWidth = 360;
    private string _searchQuery = "";

    public string? ActiveWorkspaceId
    {
        get => _activeWorkspaceId;
        set
        {
            if (SetProperty(ref _activeWorkspaceId, value))
            {
                host.Settings.Set(SettingKeys.ActiveWorkspaceId, value ?? "");
            }
        }
    }

    public string? ActiveConversationId
    {
        get => _activeConversationId;
        set
        {
            if (SetProperty(ref _activeConversationId, value) && value is not null)
            {
                host.Settings.Set(SettingKeys.LastWorkConversation, value);
            }
        }
    }

    public string RightTab
    {
        get => _rightTab;
        set
        {
            if (SetProperty(ref _rightTab, value))
            {
                host.Settings.Set(SettingKeys.WorkRightPanel, value);
            }
        }
    }

    public bool RightPanelOpen
    {
        get => _rightPanelOpen;
        set
        {
            if (SetProperty(ref _rightPanelOpen, value))
            {
                host.Settings.Set(SettingKeys.WorkRightPanelOpen, value);
            }
        }
    }

    public double RightPanelWidth
    {
        get => _rightPanelWidth;
        set
        {
            var clamped = Math.Clamp(value, 280, 620);
            if (SetProperty(ref _rightPanelWidth, clamped))
            {
                host.Settings.Set(SettingKeys.WorkRightPanelWidth, clamped);
            }
        }
    }

    public string SearchQuery
    {
        get => _searchQuery;
        set => SetProperty(ref _searchQuery, value);
    }

    public void LoadPreferences()
    {
        var savedWs = host.Settings.Get<string?>(SettingKeys.ActiveWorkspaceId, null);
        _activeWorkspaceId = string.IsNullOrWhiteSpace(savedWs) ? null : savedWs;
        _rightTab = host.Settings.Get(SettingKeys.WorkRightPanel, "files");
        _rightPanelOpen = host.Settings.Get(SettingKeys.WorkRightPanelOpen, true);
        _rightPanelWidth = Math.Clamp(host.Settings.Get(SettingKeys.WorkRightPanelWidth, 360.0), 280, 620);
    }

    public List<Workspace> ListWorkspaces() => host.Workspaces.List();

    public string GetWorkingRoot()
    {
        if (ActiveWorkspaceId is not null && host.Workspaces.Get(ActiveWorkspaceId) is { } ws)
        {
            return ws.RootPath;
        }

        return host.Settings.GetDefaultWorkingDirectory();
    }

    public List<Conversation> ListConversations()
    {
        var query = SearchQuery.Trim();
        var list = query.Length == 0
            ? host.Conversations.List(AppMode.Work, ActiveWorkspaceId, includeAllWorkspaces: ActiveWorkspaceId is null)
            : host.Conversations.Search(query).Where(c => c.Mode == AppMode.Work).ToList();
        return list;
    }

    public Conversation CreateConversation(string? title = null)
    {
        var conv = host.Conversations.Create(title ?? "新对话", AppMode.Work, ConversationOrigin.Main, ActiveWorkspaceId);
        ActiveConversationId = conv.Id;
        return conv;
    }

    public Conversation EnsureActiveConversation()
    {
        if (ActiveConversationId is not null && host.Conversations.Get(ActiveConversationId) is { } existing)
        {
            return existing;
        }

        var saved = host.Settings.Get<string?>(SettingKeys.LastWorkConversation, null);
        if (!string.IsNullOrWhiteSpace(saved) && host.Conversations.Get(saved) is { Mode: AppMode.Work } last)
        {
            ActiveConversationId = last.Id;
            return last;
        }

        var first = ListConversations().FirstOrDefault();
        if (first is not null)
        {
            ActiveConversationId = first.Id;
            return first;
        }

        return CreateConversation();
    }
}
