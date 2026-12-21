using Mochi.App.Abstractions;
using Mochi.Core.Domain;

namespace Mochi.App.Shell;

public sealed class NavigationService : INavigationService
{
    public event Action<AppMode>? ModeRequested;
    public event Action<string?>? SettingsRequested;
    public event Action<string, string?>? DailySectionRequested;
    public event Action<string>? SummarizeRequested;
    public event Action<string>? OpenConversationRequested;
    public event Action? NewConversationRequested;
    public event Action? OverlayToggleRequested;

    public AppMode CurrentMode { get; set; } = AppMode.Daily;
    public bool InSettings { get; set; }

    public void SwitchMode(AppMode mode)
    {
        InSettings = false;
        CurrentMode = mode;
        ModeRequested?.Invoke(mode);
    }

    public void OpenSettings(string? section = null)
    {
        InSettings = true;
        SettingsRequested?.Invoke(section);
    }

    public void CloseSettings() => SwitchMode(CurrentMode);

    public void OpenDailySection(string section, string? itemId = null)
    {
        InSettings = false;
        CurrentMode = AppMode.Daily;
        DailySectionRequested?.Invoke(section, itemId);
    }

    public void OpenDailyChatWithDraft(string text)
    {
        InSettings = false;
        CurrentMode = AppMode.Daily;
        SummarizeRequested?.Invoke(text);
    }

    public void OpenConversation(string conversationId)
    {
        InSettings = false;
        OpenConversationRequested?.Invoke(conversationId);
    }

    public void RequestNewConversation() => NewConversationRequested?.Invoke();

    public void RequestOverlayToggle() => OverlayToggleRequested?.Invoke();
}
