using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Mochi.App.Abstractions;
using Mochi.App.Common;
using Mochi.Core.Domain;
using Mochi.Core.Sessions;

namespace Mochi.App.Features.Work;

public sealed class AuditRowViewModel(AuditEntry entry)
{
    public AuditEntry Entry { get; } = entry;
    public ToolRisk Risk => Entry.Risk;
    public string RiskText => AppUtilities.RiskLabel(Entry.Risk);
    public string ToolName => Entry.ToolName;
    public string TimeText => AppUtilities.FormatRelativeTime(Entry.Timestamp);
    public string Summary => Entry.Summary ?? "";
    public bool HasSummary => !string.IsNullOrWhiteSpace(Entry.Summary);
    public bool IsError => Entry.IsError;

    public string DetailLine
    {
        get
        {
            var kindLabel = Entry.Kind == "approval" ? "审批" : "调用";
            var decisionPart = string.IsNullOrWhiteSpace(Entry.Decision) ? "" : $" · {Entry.Decision}";
            var scopePart = string.IsNullOrWhiteSpace(Entry.Scope) ? "" : $" ({Entry.Scope})";
            return kindLabel + decisionPart + scopePart;
        }
    }
}

public sealed partial class AuditPanelViewModel : ViewModelBase
{
    private readonly SessionEngine _sessions;
    private readonly IUiDispatcher _dispatcher;
    private string? _conversationId;

    [ObservableProperty]
    private string _emptyText = "尚未选择对话。";

    [ObservableProperty]
    private bool _isEmpty = true;

    public AuditPanelViewModel(SessionEngine sessions, AppEventBus events, IUiDispatcher dispatcher)
    {
        _sessions = sessions;
        _dispatcher = dispatcher;
        Track(events.Subscribe<AuditChangedEvent>(OnAuditChanged));
    }

    public ObservableCollection<AuditRowViewModel> Entries { get; } = [];

    public void SetConversation(string? conversationId)
    {
        _conversationId = conversationId;
        Refresh();
    }

    public void Refresh()
    {
        Entries.Clear();
        if (string.IsNullOrEmpty(_conversationId))
        {
            EmptyText = "尚未选择对话。";
            IsEmpty = true;
            return;
        }

        var entries = _sessions.ListAuditEntries(_conversationId);
        foreach (var entry in entries)
        {
            Entries.Add(new AuditRowViewModel(entry));
        }

        EmptyText = "本对话还没有工具调用或审批记录。";
        IsEmpty = Entries.Count == 0;
    }

    private void OnAuditChanged(AuditChangedEvent ev)
    {
        if (ev.ConversationId == _conversationId)
        {
            _dispatcher.TryEnqueue(Refresh);
        }
    }
}
