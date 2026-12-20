using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;
using Mochi.Core;
using Mochi.Core.Agent;
using Mochi.Core.Data;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI.Core;

namespace Mochi.App.Features.Chat;

internal static class ChatDrafts
{
    private static readonly Dictionary<string, string> Texts = new();
    private static readonly Dictionary<string, List<MessageReference>> References = new();
    private static readonly Dictionary<string, List<AttachmentInput>> Attachments = new();

    public static string GetText(string sessionId)
        => Texts.TryGetValue(sessionId, out var text) ? text : "";

    public static void SetText(string sessionId, string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            Texts.Remove(sessionId);
        }
        else
        {
            Texts[sessionId] = text;
        }
    }

    public static List<MessageReference> GetReferences(string sessionId)
        => References.TryGetValue(sessionId, out var list) ? list.ToList() : [];

    public static List<AttachmentInput> GetAttachments(string sessionId)
        => Attachments.TryGetValue(sessionId, out var list) ? list.ToList() : [];

    public static void SetPending(string sessionId, IReadOnlyList<MessageReference> references, IReadOnlyList<AttachmentInput> attachments)
    {
        if (references.Count == 0)
        {
            References.Remove(sessionId);
        }
        else
        {
            References[sessionId] = references.ToList();
        }

        if (attachments.Count == 0)
        {
            Attachments.Remove(sessionId);
        }
        else
        {
            Attachments[sessionId] = attachments.ToList();
        }
    }

    public static void Clear(string sessionId)
    {
        Texts.Remove(sessionId);
        References.Remove(sessionId);
        Attachments.Remove(sessionId);
    }
}

internal static class ChatHelpers
{
    public static bool ShouldSendOnEnter(SettingsService settings)
        => settings.Get(SettingKeys.SendKeyMode, "enter") != "ctrlenter";

    public static bool IsEnterToSendPressed(SettingsService settings, VirtualKey key, out bool insertNewline)
    {
        insertNewline = false;
        if (key != VirtualKey.Enter)
        {
            return false;
        }

        var ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down);
        var shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down);
        var enterSends = ShouldSendOnEnter(settings);
        if (enterSends)
        {
            if (ctrl || shift)
            {
                insertNewline = true;
                return false;
            }

            return true;
        }

        if (ctrl)
        {
            return true;
        }

        insertNewline = true;
        return false;
    }

    public static (string Placeholder, string Tooltip) GetComposerHints(SettingsService settings, bool compact)
    {
        var enterSends = ShouldSendOnEnter(settings);
        var keyHint = enterSends ? "Enter 发送，Ctrl+Enter 换行" : "Ctrl+Enter 发送，Enter 换行";
        if (compact)
        {
            return ($"描述任务或提问…（{keyHint}）", $"{keyHint}；输入 / 插入指令，输入 @ 引用内容");
        }

        return ($"说点什么…（{keyHint}；/ 指令，@ 引用）", $"{keyHint}；支持拖拽或粘贴文件与图片");
    }

    public static ListViewItem BuildSessionItem(SessionRecord session)
    {
        var stack = new StackPanel { Spacing = 2 };
        var title = new TextBlock
        {
            Text = session.Title,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var originLabel = session.Origin switch
        {
            SessionOrigin.Work => "工作",
            SessionOrigin.Pet => "桌宠",
            _ => "日常",
        };
        var metaText = $"{(session.Pinned ? "置顶 · " : "")}{originLabel} · {AppHelpers.FormatShortTime(session.UpdatedAt)}";
        var meta = new TextBlock
        {
            Text = metaText,
            FontSize = 11,
            Opacity = 0.65,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        stack.Children.Add(title);
        stack.Children.Add(meta);
        var item = new ListViewItem { Content = stack, Tag = session.Id };
        ToolTipService.SetToolTip(item, session.Title);
        AutomationProperties.SetName(item, session.Title);
        if (session.Pinned)
        {
            AutomationProperties.SetHelpText(item, "已置顶");
        }

        return item;
    }

    public static async Task<(bool Exported, string? FileName, string? Error)> ExportSessionAsync(SessionStore sessions, string sessionId, XamlRoot? xamlRoot)
    {
        var session = sessions.GetSession(sessionId);
        if (session is null)
        {
            return (false, null, "会话不存在。");
        }

        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = SanitizeFileName(session.Title),
        };
        picker.FileTypeChoices.Add("Markdown", [".md"]);
        if (!AppHelpers.InitPicker(picker))
        {
            return (false, null, "无法打开保存对话框。");
        }

        var file = await picker.PickSaveFileAsync();
        if (file is null)
        {
            return (false, null, null);
        }

        var markdown = SessionExporter.ToMarkdown(session, sessions.GetMessages(sessionId));
        await File.WriteAllTextAsync(file.Path, markdown);
        return (true, file.Name, null);
    }

    public static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(ch => invalid.Contains(ch) ? '_' : ch).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? "mochi-export" : cleaned;
    }
}
