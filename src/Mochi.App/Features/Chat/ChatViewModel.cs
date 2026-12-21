using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Agents.AI;
using Mochi.App.Abstractions;
using Mochi.App.Common;
using Mochi.Core.Domain;
using Mochi.Core.Sessions;
using Mochi.Core.Storage.Repositories;

namespace Mochi.App.Features.Chat;

public sealed partial class ChatViewModel : ViewModelBase
{
    private readonly ConversationRepository _conversations;
    private readonly ProviderRepository _providers;
    private readonly SessionEngine _sessions;
    private readonly AppEventBus _events;
    private readonly IUiDispatcher _dispatcher;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title))]
    [NotifyPropertyChangedFor(nameof(EnabledToolGroups))]
    [NotifyPropertyChangedFor(nameof(SelectedProviderId))]
    private Conversation? _conversation;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _harnessMode = "plan";

    [ObservableProperty]
    private IReadOnlyList<TodoItem> _harnessTodos = [];

    [ObservableProperty]
    private string? _statusError;

    [ObservableProperty]
    private bool _isEmpty = true;

    public ChatViewModel(
        AppMode mode,
        ConversationRepository conversations,
        ProviderRepository providers,
        SessionEngine sessions,
        AppEventBus events,
        IUiDispatcher dispatcher)
    {
        Mode = mode;
        _conversations = conversations;
        _providers = providers;
        _sessions = sessions;
        _events = events;
        _dispatcher = dispatcher;

        Messages.CollectionChanged += (_, _) => IsEmpty = Messages.Count == 0;

        Track(_events.Subscribe<MessageUpsertedEvent>(OnMessageUpserted));
        Track(_events.Subscribe<ConversationResetEvent>(OnConversationReset));
        Track(_events.Subscribe<ConversationChangedEvent>(OnConversationChanged));
        Track(_events.Subscribe<HarnessStateEvent>(OnHarnessState));
        Track(_events.Subscribe<DataChangedEvent>(OnDataChanged));
    }

    public event Action? ProvidersChanged;
    public event Action? MessageUpdatedInPlace;

    public AppMode Mode { get; }
    public ChatDraftStore Drafts { get; } = new();
    public ObservableCollection<MessageEntry> Messages { get; } = [];

    public string Title => Conversation?.Title ?? "新对话";
    public string? SelectedProviderId => Conversation?.ProviderId;

    public HashSet<string> EnabledToolGroups
    {
        get
        {
            var raw = Conversation?.EnabledToolGroups;
            return raw is { Count: > 0 }
                ? new HashSet<string>(raw, StringComparer.OrdinalIgnoreCase)
                : ToolGroups.DefaultFor(Mode);
        }
    }

    public List<ProviderProfile> ListProviders() => _providers.List();
    public string? GetDefaultProviderId() => _providers.GetDefault()?.Id;

    public void AttachConversation(Conversation? conversation)
    {
        Conversation = conversation;
        StatusError = null;
        if (conversation is null)
        {
            IsBusy = false;
            HarnessMode = "plan";
            HarnessTodos = [];
            Messages.Clear();
            return;
        }

        var msgs = _conversations.GetMessages(conversation.Id);
        ReplaceAllMessages(msgs);
        IsBusy = msgs.Any(m => m.Status == MessageStatus.Streaming);
    }

    public void RefreshConversationFromDb()
    {
        if (Conversation is null)
        {
            return;
        }

        var latest = _conversations.Get(Conversation.Id);
        if (latest is not null)
        {
            Conversation = latest;
        }
    }

    public void SetProvider(string providerId)
    {
        if (Conversation is null)
        {
            return;
        }

        var updated = Conversation with { ProviderId = providerId };
        _conversations.Update(updated);
        Conversation = updated;
        _events.Publish(new ConversationChangedEvent(updated));
    }

    public void ToggleToolGroup(string groupKey, bool enabled)
    {
        if (Conversation is null)
        {
            return;
        }

        var groups = EnabledToolGroups;
        if (enabled)
        {
            groups.Add(groupKey);
        }
        else
        {
            groups.Remove(groupKey);
        }

        Conversation = _sessions.UpdateToolGroups(Conversation.Id, groups);
    }

    public async Task SendAsync(string text, IReadOnlyList<MessageReference> references, IReadOnlyList<AttachmentInput> attachments)
    {
        if (Conversation?.Id is not { } targetId)
        {
            return;
        }

        var providerId = Conversation.ProviderId;
        StatusError = null;
        IsBusy = true;
        try
        {
            await _sessions.RunTurnAsync(targetId, text, providerId, references, attachments);
        }
        catch (Exception ex)
        {
            if (Conversation?.Id == targetId)
            {
                StatusError = ex.Message;
            }
        }
        finally
        {
            if (Conversation?.Id == targetId)
            {
                RefreshConversationFromDb();
                IsBusy = false;
            }
        }
    }

    public async Task StopAsync()
    {
        if (Conversation?.Id is not { } targetId)
        {
            return;
        }

        await _sessions.CancelTurnAsync(targetId);
        if (Conversation?.Id == targetId)
        {
            IsBusy = false;
        }
    }

    public async Task ResolveApprovalAsync(string requestId, ApprovalDecision decision, ApprovalScope scope)
    {
        if (Conversation?.Id is not { } targetId)
        {
            return;
        }

        StatusError = null;
        IsBusy = true;
        try
        {
            await _sessions.ResolveApprovalAsync(targetId, requestId, decision, scope);
        }
        catch (Exception ex)
        {
            if (Conversation?.Id == targetId)
            {
                StatusError = ex.Message;
            }
        }
        finally
        {
            if (Conversation?.Id == targetId)
            {
                IsBusy = false;
            }
        }
    }

    public async Task AnswerCardAsync(string requestId, string answerJson)
    {
        if (Conversation?.Id is not { } targetId)
        {
            return;
        }

        try
        {
            await _sessions.AnswerCardAsync(targetId, requestId, answerJson);
        }
        catch (Exception ex)
        {
            if (Conversation?.Id == targetId)
            {
                StatusError = ex.Message;
            }
        }
    }

    public async Task CancelCardAsync(string requestId)
    {
        if (Conversation?.Id is not { } targetId)
        {
            return;
        }

        try
        {
            await _sessions.CancelCardAsync(targetId, requestId);
        }
        catch (Exception ex)
        {
            if (Conversation?.Id == targetId)
            {
                StatusError = ex.Message;
            }
        }
    }

    public async Task<string?> UndoAsync(int userSeq)
    {
        if (Conversation?.Id is not { } targetId)
        {
            return null;
        }

        try
        {
            return await _sessions.UndoToBeforeUserMessageAsync(targetId, userSeq);
        }
        catch (Exception ex)
        {
            if (Conversation?.Id == targetId)
            {
                StatusError = ex.Message;
            }

            return null;
        }
    }

    public async Task<Conversation?> ForkAsync(int userSeq)
    {
        if (Conversation?.Id is not { } targetId)
        {
            return null;
        }

        try
        {
            return await _sessions.ForkFromUserMessageAsync(targetId, userSeq);
        }
        catch (Exception ex)
        {
            if (Conversation?.Id == targetId)
            {
                StatusError = ex.Message;
            }

            return null;
        }
    }

    public async Task RegenerateAsync(int userSeq)
    {
        if (Conversation?.Id is not { } targetId)
        {
            return;
        }

        var providerId = Conversation.ProviderId;
        StatusError = null;
        IsBusy = true;
        try
        {
            await _sessions.RegenerateFromUserMessageAsync(targetId, userSeq, providerId);
        }
        catch (Exception ex)
        {
            if (Conversation?.Id == targetId)
            {
                StatusError = ex.Message;
            }
        }
        finally
        {
            if (Conversation?.Id == targetId)
            {
                IsBusy = false;
            }
        }
    }

    private void ReplaceAllMessages(IReadOnlyList<MessageEntry> messages)
    {
        Messages.Clear();
        foreach (var msg in messages)
        {
            Messages.Add(msg);
        }

        IsEmpty = Messages.Count == 0;
    }

    private void OnMessageUpserted(MessageUpsertedEvent ev)
    {
        var activeId = Conversation?.Id;
        if (activeId is null || ev.Message.ConversationId != activeId)
        {
            return;
        }

        var message = ev.Message;
        _dispatcher.TryEnqueue(() =>
        {
            if (Conversation?.Id != activeId)
            {
                return;
            }

            if (Messages.Count > 0 && string.Equals(Messages[^1].Id, message.Id, StringComparison.Ordinal))
            {
                Messages[^1] = message;
            }
            else
            {
                var idx = -1;
                for (var i = Messages.Count - 1; i >= 0; i--)
                {
                    if (string.Equals(Messages[i].Id, message.Id, StringComparison.Ordinal))
                    {
                        idx = i;
                        break;
                    }
                }

                if (idx >= 0)
                {
                    Messages[idx] = message;
                }
                else
                {
                    Messages.Add(message);
                }
            }

            MessageUpdatedInPlace?.Invoke();
        });
    }

    private void OnConversationReset(ConversationResetEvent ev)
    {
        var activeId = Conversation?.Id;
        if (activeId is null || ev.ConversationId != activeId)
        {
            return;
        }

        _dispatcher.TryEnqueue(() =>
        {
            if (Conversation?.Id != activeId)
            {
                return;
            }

            ReplaceAllMessages(_conversations.GetMessages(activeId));
        });
    }

    private void OnConversationChanged(ConversationChangedEvent ev)
    {
        var activeId = Conversation?.Id;
        if (activeId is null || ev.Conversation.Id != activeId)
        {
            return;
        }

        _dispatcher.TryEnqueue(() =>
        {
            if (Conversation?.Id == activeId)
            {
                Conversation = ev.Conversation;
            }
        });
    }

    private void OnHarnessState(HarnessStateEvent ev)
    {
        var activeId = Conversation?.Id;
        if (activeId is null || ev.ConversationId != activeId)
        {
            return;
        }

        _dispatcher.TryEnqueue(() =>
        {
            if (Conversation?.Id != activeId)
            {
                return;
            }

            HarnessMode = string.IsNullOrWhiteSpace(ev.Mode) ? "plan" : ev.Mode;
            HarnessTodos = ev.Todos;
        });
    }

    private void OnDataChanged(DataChangedEvent ev)
    {
        if (ev.Kind == "providers")
        {
            _dispatcher.TryEnqueue(() => ProvidersChanged?.Invoke());
        }
    }
}
