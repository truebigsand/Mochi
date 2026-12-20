using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;
using Mochi.Core;
using Mochi.Core.Data;

namespace Mochi.App.Shell;

internal sealed record GlobalSearchHit(string Kind, string Id, string Title, string Subtitle, SessionOrigin? Origin = null);

internal static class GlobalSearchDialog
{
    public static async Task<GlobalSearchHit?> ShowAsync(AppServices services, XamlRoot? xamlRoot)
    {
        if (xamlRoot is null)
        {
            return null;
        }

        var searchBox = new TextBox
        {
            PlaceholderText = "搜索会话、笔记、待办、记录…",
            Width = 460,
        };
        AutomationProperties.SetName(searchBox, "全局搜索");

        var resultsList = new ListView
        {
            Width = 460,
            Height = 320,
            SelectionMode = ListViewSelectionMode.Single,
            ItemContainerStyle = Application.Current.Resources.TryGetValue("SessionListItemStyle", out var style) ? style as Style : null,
        };
        AutomationProperties.SetName(resultsList, "全局搜索结果");

        var emptyText = new TextBlock
        {
            Text = "输入关键词查找会话、笔记、待办与记录。",
            FontSize = 12,
            Opacity = 0.65,
            Margin = new Thickness(4, 6, 4, 0),
        };

        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(searchBox);
        panel.Children.Add(emptyText);
        panel.Children.Add(resultsList);

        var dialog = new ContentDialog
        {
            Title = "统一搜索",
            Content = panel,
            PrimaryButtonText = "跳转",
            CloseButtonText = "关闭",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
        };

        GlobalSearchHit? selected = null;
        var queue = DispatcherQueue.GetForCurrentThread();
        var debounce = queue?.CreateTimer();
        if (debounce is not null)
        {
            debounce.Interval = TimeSpan.FromMilliseconds(150);
            debounce.IsRepeating = false;
        }

        void RunSearch()
        {
            var term = searchBox.Text.Trim();
            resultsList.Items.Clear();
            selected = null;
            dialog.IsPrimaryButtonEnabled = false;
            if (term.Length == 0)
            {
                emptyText.Text = "输入关键词查找会话、笔记、待办与记录。";
                emptyText.Visibility = Visibility.Visible;
                return;
            }

            var hits = new List<GlobalSearchHit>();
            foreach (var session in services.Sessions.SearchSessions(term).Take(10))
            {
                var origin = session.Origin switch
                {
                    SessionOrigin.Work => "工作会话",
                    SessionOrigin.Pet => "桌宠会话",
                    _ => "日常会话",
                };
                hits.Add(new GlobalSearchHit("session", session.Id, session.Title, $"{origin} · {AppHelpers.FormatShortTime(session.UpdatedAt)}", session.Origin));
            }

            foreach (var note in services.Data.SearchNotes(term, 10))
            {
                var title = string.IsNullOrWhiteSpace(note.Title) ? "未命名笔记" : note.Title;
                hits.Add(new GlobalSearchHit("note", note.Id, title, $"笔记 · {AppHelpers.TruncateSnippet(note.ContentMd, 40)}"));
            }

            foreach (var todo in services.Data.SearchTodos(term, 10))
            {
                var state = todo.Status == TodoStatuses.Done ? "已完成" : "未完成";
                hits.Add(new GlobalSearchHit("todo", todo.Id, todo.Title, $"待办 · {state}"));
            }

            foreach (var fragment in services.Data.SearchFragments(term, 10))
            {
                hits.Add(new GlobalSearchHit("fragment", fragment.Id, AppHelpers.TruncateSnippet(fragment.Text, 36), $"记录 · {AppHelpers.FormatShortTime(fragment.CreatedAt)}"));
            }

            foreach (var hit in hits)
            {
                var stack = new StackPanel { Spacing = 2 };
                stack.Children.Add(new TextBlock { Text = hit.Title, TextTrimming = TextTrimming.CharacterEllipsis });
                stack.Children.Add(new TextBlock { Text = hit.Subtitle, FontSize = 11, Opacity = 0.65, TextTrimming = TextTrimming.CharacterEllipsis });
                var item = new ListViewItem { Content = stack, Tag = hit };
                ToolTipService.SetToolTip(item, hit.Title);
                resultsList.Items.Add(item);
            }

            if (hits.Count == 0)
            {
                emptyText.Text = "没有找到匹配的内容。";
                emptyText.Visibility = Visibility.Visible;
            }
            else
            {
                emptyText.Visibility = Visibility.Collapsed;
                resultsList.SelectedIndex = 0;
            }
        }

        searchBox.TextChanged += (_, _) =>
        {
            if (debounce is null)
            {
                RunSearch();
            }
            else
            {
                debounce.Stop();
                debounce.Start();
            }
        };

        if (debounce is not null)
        {
            debounce.Tick += (_, _) => RunSearch();
        }

        resultsList.SelectionChanged += (_, _) =>
        {
            selected = (resultsList.SelectedItem as ListViewItem)?.Tag as GlobalSearchHit;
            dialog.IsPrimaryButtonEnabled = selected is not null;
        };

        var doubleTappedConfirmed = false;
        resultsList.DoubleTapped += (_, _) =>
        {
            if (selected is not null)
            {
                doubleTappedConfirmed = true;
                dialog.Hide();
            }
        };

        dialog.Opened += (_, _) => searchBox.Focus(FocusState.Programmatic);
        dialog.Closed += (_, _) => debounce?.Stop();

        var result = await AppHelpers.SafeShowDialogAsync(dialog, xamlRoot);
        return result == ContentDialogResult.Primary || doubleTappedConfirmed ? selected : null;
    }
}
