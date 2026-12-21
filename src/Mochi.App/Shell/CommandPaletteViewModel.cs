using Mochi.App.Abstractions;
using Mochi.App.Common;
using Mochi.Core.Domain;
using Mochi.Core.Storage.Repositories;

namespace Mochi.App.Shell;

public sealed record CommandPaletteItem(string Group, string Glyph, string Title, string Subtitle, Action Action);

public sealed class CommandPaletteViewModel(
    ConversationRepository conversations,
    NoteRepository notes,
    CaptureRepository captures,
    TodoRepository todos,
    INavigationService navigation,
    Func<string> getNextPaletteLabel,
    Action togglePalette) : ViewModelBase
{
    public List<CommandPaletteItem> Search(string rawQuery)
    {
        var query = rawQuery.Trim();
        var list = new List<CommandPaletteItem>();

        var quickActions = new List<CommandPaletteItem>
        {
            new("快捷操作", "\uE710", "新建日常对话", "切到日常模式并创建对话", () =>
            {
                navigation.SwitchMode(AppMode.Daily);
                navigation.RequestNewConversation();
            }),
            new("快捷操作", "\uE821", "新建工作对话", "切到工作模式并创建对话", () =>
            {
                navigation.SwitchMode(AppMode.Work);
                navigation.RequestNewConversation();
            }),
            new("快捷操作", "\uE790", $"切换为「{getNextPaletteLabel()}」主题", "立即生效并保存偏好", togglePalette),
            new("快捷操作", "\uE8A7", "显示 / 隐藏悬浮窗", "右上角亦可点击切换", navigation.RequestOverlayToggle),
            new("快捷操作", "\uE713", "打开设置", "模型、工具策略、外观与数据", () => navigation.OpenSettings()),
        };

        foreach (var action in quickActions)
        {
            if (query.Length == 0
                || action.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || action.Subtitle.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                list.Add(action);
            }
        }

        foreach (var conv in conversations.Search(query, 8))
        {
            var modeText = conv.Mode == AppMode.Work ? "工作" : "日常";
            var captured = conv;
            list.Add(new("对话", "\uE8BD", captured.Title, $"{modeText} · {AppUtilities.FormatRelativeTime(captured.UpdatedAt)}", () => navigation.OpenConversation(captured.Id)));
        }

        foreach (var note in notes.Search(query, 5))
        {
            var captured = note;
            list.Add(new("笔记", "\uE70B", captured.Title, AppUtilities.FormatRelativeTime(captured.UpdatedAt), () => navigation.OpenDailySection("notes", captured.Id)));
        }

        foreach (var capture in captures.Search(query, 5))
        {
            var captured = capture;
            var preview = captured.Text.ReplaceLineEndings(" ").Trim();
            if (preview.Length > 48) preview = preview[..48] + "…";
            list.Add(new("速记", "\uE8A5", preview, AppUtilities.FormatRelativeTime(captured.CreatedAt), () => navigation.OpenDailySection("captures", captured.Id)));
        }

        foreach (var todo in todos.Search(query, 5))
        {
            var captured = todo;
            var statusLabel = captured.Status == TodoStatuses.Done ? "已完成" : "待办";
            list.Add(new("待办", "\uE73E", captured.Title, statusLabel, () => navigation.OpenDailySection("todos", captured.Id)));
        }

        return list;
    }
}
