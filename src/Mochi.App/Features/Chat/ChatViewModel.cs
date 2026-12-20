using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Agents.AI;
using Mochi.App.Services;
using Mochi.Core.Domain;

namespace Mochi.App.Features.Chat;

public sealed class ChatViewModel(AppHost host, AppMode mode) : ObservableObject
{
    private Conversation? _conversation;
    private bool _isBusy;
    private string _harnessMode = "plan";
    private IReadOnlyList<TodoItem> _harnessTodos = [];
    private string? _statusError;

    public AppMode Mode { get; } = mode;
    public ChatDraftStore Drafts { get; } = new();

    public Conversation? Conversation
    {
        get => _conversation;
        private set
        {
            if (SetProperty(ref _conversation, value))
            {
                OnPropertyChanged(nameof(Title));
                OnPropertyChanged(nameof(EnabledToolGroups));
                OnPropertyChanged(nameof(SelectedProviderId));
            }
        }
    }

    public string Title => Conversation?.Title ?? "新对话";

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public string HarnessMode
    {
        get => _harnessMode;
        private set => SetProperty(ref _harnessMode, value);
    }

    public IReadOnlyList<TodoItem> HarnessTodos
    {
        get => _harnessTodos;
        private set => SetProperty(ref _harnessTodos, value);
    }

    public string? StatusError
    {
        get => _statusError;
        set => SetProperty(ref _statusError, value);
    }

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

    public List<MessageEntry> LoadMessages()
        => Conversation is null ? [] : host.Conversations.GetMessages(Conversation.Id);

    public bool HasAnyProvider() => host.Providers.List().Count > 0;

    public List<ProviderProfile> ListProviders() => host.Providers.List();

    public void AttachConversation(Conversation? conversation)
    {
        Conversation = conversation;
        StatusError = null;
        if (conversation is null)
        {
            IsBusy = false;
            HarnessMode = "plan";
            HarnessTodos = [];
            return;
        }

        var msgs = host.Conversations.GetMessages(conversation.Id);
        IsBusy = msgs.Any(m => m.Status == MessageStatus.Streaming);
    }

    public void RefreshConversationFromDb()
    {
        if (Conversation is null)
        {
            return;
        }

        var latest = host.Conversations.Get(Conversation.Id);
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
        host.Conversations.Update(updated);
        Conversation = updated;
        host.Events.Publish(new ConversationChangedEvent(updated));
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

        Conversation = host.Sessions.UpdateToolGroups(Conversation.Id, groups);
    }

    public void ApplyHarnessState(HarnessStateEvent state)
    {
        if (Conversation is null || state.ConversationId != Conversation.Id)
        {
            return;
        }

        HarnessMode = string.IsNullOrWhiteSpace(state.Mode) ? "plan" : state.Mode;
        HarnessTodos = state.Todos;
    }

    public void SetBusy(bool busy) => IsBusy = busy;

    public async Task SendAsync(string text, IReadOnlyList<MessageReference> references, IReadOnlyList<AttachmentInput> attachments)
    {
        if (Conversation is null)
        {
            return;
        }

        StatusError = null;
        IsBusy = true;
        try
        {
            await host.Sessions.RunTurnAsync(Conversation.Id, text, Conversation.ProviderId, references, attachments);
        }
        catch (Exception ex)
        {
            StatusError = ex.Message;
        }
        finally
        {
            RefreshConversationFromDb();
            IsBusy = false;
        }
    }

    public async Task StopAsync()
    {
        if (Conversation is null)
        {
            return;
        }

        await host.Sessions.CancelTurnAsync(Conversation.Id);
        IsBusy = false;
    }

    public async Task ResolveApprovalAsync(string requestId, ApprovalDecision decision, ApprovalScope scope)
    {
        if (Conversation is null)
        {
            return;
        }

        StatusError = null;
        IsBusy = true;
        try
        {
            await host.Sessions.ResolveApprovalAsync(Conversation.Id, requestId, decision, scope);
        }
        catch (Exception ex)
        {
            StatusError = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task<string?> UndoAsync(int userSeq)
    {
        if (Conversation is null)
        {
            return null;
        }

        try
        {
            return await host.Sessions.UndoToBeforeUserMessageAsync(Conversation.Id, userSeq);
        }
        catch (Exception ex)
        {
            StatusError = ex.Message;
            return null;
        }
    }

    public async Task<Conversation?> ForkAsync(int userSeq)
    {
        if (Conversation is null)
        {
            return null;
        }

        try
        {
            return await host.Sessions.ForkFromUserMessageAsync(Conversation.Id, userSeq);
        }
        catch (Exception ex)
        {
            StatusError = ex.Message;
            return null;
        }
    }

    public async Task RegenerateAsync(int userSeq)
    {
        if (Conversation is null)
        {
            return;
        }

        StatusError = null;
        IsBusy = true;
        try
        {
            await host.Sessions.RegenerateFromUserMessageAsync(Conversation.Id, userSeq, Conversation.ProviderId);
        }
        catch (Exception ex)
        {
            StatusError = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
