using Mochi.Core.Domain;

namespace Mochi.App.Abstractions;

public interface INavigationService
{
    event Action<AppMode>? ModeRequested;
    event Action<string?>? SettingsRequested;
    event Action<string, string?>? DailySectionRequested;
    event Action<string, IReadOnlyList<MessageReference>?>? SummarizeRequested;
    event Action<string>? OpenConversationRequested;
    event Action? NewConversationRequested;
    event Action? OverlayToggleRequested;

    AppMode CurrentMode { get; set; }
    bool InSettings { get; set; }

    void SwitchMode(AppMode mode);
    void OpenSettings(string? section = null);
    void CloseSettings();
    void OpenDailySection(string section, string? itemId = null);
    void OpenDailyChatWithDraft(string text, IReadOnlyList<MessageReference>? references = null);
    void OpenConversation(string conversationId);
    void RequestNewConversation();
    void RequestOverlayToggle();
}
