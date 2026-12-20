using Mochi.Core.Domain;

namespace Mochi.App.Services;

public sealed class NavigationService
{
    public event Action<AppMode>? ModeRequested;
    public event Action<string?>? SettingsRequested;
    public event Action<string>? DailySectionRequested;
    public event Action<string, string?>? DeliverRequested;
    public event Action<string>? OpenConversationRequested;
    public event Action? NewConversationRequested;
    public event Action? CommandPaletteRequested;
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

    public void OpenDailySection(string section)
    {
        InSettings = false;
        CurrentMode = AppMode.Daily;
        DailySectionRequested?.Invoke(section);
    }

    public void DeliverToConversation(string text, string? conversationId = null)
    {
        InSettings = false;
        DeliverRequested?.Invoke(text, conversationId);
    }

    public void OpenConversation(string conversationId)
    {
        InSettings = false;
        OpenConversationRequested?.Invoke(conversationId);
    }

    public void RequestNewConversation() => NewConversationRequested?.Invoke();

    public void RequestCommandPalette() => CommandPaletteRequested?.Invoke();

    public void RequestOverlayToggle() => OverlayToggleRequested?.Invoke();
}
