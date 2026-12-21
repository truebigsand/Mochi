using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Mochi.App.Abstractions;
using Mochi.App.Common;
using Mochi.Core.Domain;
using Mochi.Core.Sessions;
using Mochi.Core.Storage;
using Mochi.Core.Storage.Repositories;

namespace Mochi.App.Features.Overlay;

public sealed record OverlayAskMessageVm(string Id, string Text, bool IsUser)
{
    public static OverlayAskMessageVm? FromEntry(MessageEntry msg)
    {
        var text = string.Join("\n", msg.Blocks.Where(b => b.Kind == BlockKind.Text && !string.IsNullOrWhiteSpace(b.Text)).Select(b => b.Text));
        var err = msg.Blocks.FirstOrDefault(b => b.Kind == BlockKind.Error)?.ErrorMessage;
        if (string.IsNullOrWhiteSpace(text) && !string.IsNullOrWhiteSpace(err))
        {
            text = "错误：" + err;
        }
        else if (string.IsNullOrWhiteSpace(text) && msg.Status == MessageStatus.Streaming)
        {
            text = "正在生成…";
        }

        return string.IsNullOrWhiteSpace(text)
            ? null
            : new OverlayAskMessageVm(msg.Id, text.Trim(), msg.Role == MessageRole.User);
    }
}

public sealed partial class OverlayAskViewModel : ViewModelBase
{
    private readonly ConversationRepository _conversations;
    private readonly SettingsRepository _settings;
    private readonly SessionEngine _sessions;
    private readonly IUiDispatcher _dispatcher;
    private string? _conversationId;

    [ObservableProperty]
    private bool _isSending;

    [ObservableProperty]
    private bool _isEmpty = true;

    [ObservableProperty]
    private string _errorText = "";

    [ObservableProperty]
    private bool _hasError;

    public OverlayAskViewModel(
        ConversationRepository conversations,
        SettingsRepository settings,
        SessionEngine sessions,
        AppEventBus events,
        IUiDispatcher dispatcher)
    {
        _conversations = conversations;
        _settings = settings;
        _sessions = sessions;
        _dispatcher = dispatcher;
        Messages.CollectionChanged += (_, _) => IsEmpty = Messages.Count == 0;
        Track(events.Subscribe<MessageUpsertedEvent>(OnMessageUpserted));
        Track(events.Subscribe<ConversationDeletedEvent>(OnConversationDeleted));
    }

    public event Action? MessagesUpdated;

    public ObservableCollection<OverlayAskMessageVm> Messages { get; } = [];
    public bool CanSend => !IsSending;

    partial void OnIsSendingChanged(bool value) => OnPropertyChanged(nameof(CanSend));
    partial void OnErrorTextChanged(string value) => HasError = !string.IsNullOrWhiteSpace(value);

    public string EnsureConversation()
    {
        if (_conversationId is not null && _conversations.Get(_conversationId) is not null)
        {
            return _conversationId;
        }

        var saved = _settings.Get<string?>(SettingKeys.OverlayConversationId, null);
        if (!string.IsNullOrWhiteSpace(saved) && _conversations.Get(saved) is not null)
        {
            _conversationId = saved;
            return saved;
        }

        var conv = _conversations.Create("悬浮快问", AppMode.Daily, ConversationOrigin.Overlay);
        _conversationId = conv.Id;
        _settings.Set(SettingKeys.OverlayConversationId, conv.Id);
        return conv.Id;
    }

    public void LoadMessages()
    {
        var convId = EnsureConversation();
        var items = _conversations.GetMessages(convId).TakeLast(12)
            .Select(OverlayAskMessageVm.FromEntry)
            .Where(vm => vm is not null)
            .Cast<OverlayAskMessageVm>()
            .ToList();

        Messages.Clear();
        foreach (var item in items)
        {
            Messages.Add(item);
        }

        IsEmpty = Messages.Count == 0;
        MessagesUpdated?.Invoke();
    }

    public async Task<bool> SendAsync(string rawText)
    {
        var text = rawText.Trim();
        if (text.Length == 0 || IsSending)
        {
            return false;
        }

        ErrorText = "";
        IsSending = true;
        try
        {
            var convId = EnsureConversation();
            await _sessions.RunTurnAsync(convId, text);
            return string.IsNullOrWhiteSpace(ErrorText);
        }
        catch (Exception ex)
        {
            ErrorText = "发送失败：" + ex.Message;
            return false;
        }
        finally
        {
            IsSending = false;
            MessagesUpdated?.Invoke();
        }
    }

    private void OnConversationDeleted(ConversationDeletedEvent ev)
    {
        if (_conversationId != ev.ConversationId)
        {
            return;
        }

        _dispatcher.TryEnqueue(() =>
        {
            if (_conversationId == ev.ConversationId)
            {
                _conversationId = null;
                Messages.Clear();
                IsEmpty = true;
                ErrorText = "";
            }
        });
    }

    private void OnMessageUpserted(MessageUpsertedEvent ev)
    {
        if (_conversationId is null || ev.Message.ConversationId != _conversationId)
        {
            return;
        }

        var vm = OverlayAskMessageVm.FromEntry(ev.Message);
        if (vm is null)
        {
            return;
        }

        _dispatcher.TryEnqueue(() =>
        {
            if (Messages.Count > 0 && string.Equals(Messages[^1].Id, vm.Id, StringComparison.Ordinal))
            {
                Messages[^1] = vm;
            }
            else
            {
                var idx = -1;
                for (var i = Messages.Count - 1; i >= 0; i--)
                {
                    if (string.Equals(Messages[i].Id, vm.Id, StringComparison.Ordinal))
                    {
                        idx = i;
                        break;
                    }
                }

                if (idx >= 0)
                {
                    Messages[idx] = vm;
                }
                else
                {
                    Messages.Add(vm);
                    while (Messages.Count > 12)
                    {
                        Messages.RemoveAt(0);
                    }
                }
            }

            MessagesUpdated?.Invoke();
        });
    }
}
