using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using Mochi.App.Abstractions;
using Mochi.App.Common;
using Mochi.App.Features.Daily;
using Mochi.Core.Domain;
using Mochi.Core.Storage;
using Mochi.Core.Storage.Repositories;
using Mochi.Core.Tools;

namespace Mochi.App.Features.Overlay;

public sealed class OverlayCaptureRowVm(CaptureItem item)
{
    public CaptureItem Item { get; } = item;
    public string Id => Item.Id;
    public bool HasAttachment => !string.IsNullOrWhiteSpace(Item.AttachmentPath);
    public string AttachmentName => !string.IsNullOrWhiteSpace(Item.AttachmentName)
        ? Item.AttachmentName!
        : (HasAttachment ? Path.GetFileName(Item.AttachmentPath!) : "");
    public string Text => !string.IsNullOrWhiteSpace(Item.Text)
        ? Item.Text
        : (HasAttachment ? AttachmentName : "");

    public string MetaText
    {
        get
        {
            var attach = HasAttachment
                ? " · " + AttachmentUiHelper.FormatFileMeta(Item.AttachmentPath, AttachmentName, Item.MediaType)
                : "";
            return $"{AppUtilities.CaptureSourceLabel(Item.Source)} · {AppUtilities.FormatRelativeTime(Item.CreatedAt)}{attach}";
        }
    }
}

public sealed partial class OverlayCaptureViewModel : ViewModelBase
{
    private readonly CaptureRepository _captures;
    private readonly TodoRepository? _todos;
    private readonly AttachmentStore? _attachments;
    private readonly AppEventBus _events;
    private readonly IClipboardService _clipboard;
    private readonly IUiDispatcher _dispatcher;
    private readonly ILogger<OverlayCaptureViewModel>? _logger;
    private (CaptureItem DeletedCapture, string CreatedTodoId)? _lastUndo;

    [ObservableProperty]
    private string _countText = "";

    [ObservableProperty]
    private bool _isEmpty = true;

    public OverlayCaptureViewModel(
        CaptureRepository captures,
        AppEventBus events,
        IClipboardService clipboard,
        IUiDispatcher dispatcher,
        ILogger<OverlayCaptureViewModel>? logger = null,
        TodoRepository? todos = null,
        AttachmentStore? attachments = null)
    {
        _captures = captures;
        _todos = todos;
        _attachments = attachments;
        _events = events;
        _clipboard = clipboard;
        _dispatcher = dispatcher;
        _logger = logger;
        Track(_events.Subscribe<DataChangedEvent>(OnDataChanged));
    }

    public event Action<string, bool, bool>? HintRequested;

    public ObservableCollection<OverlayCaptureRowVm> RecentItems { get; } = [];

    public void Refresh()
    {
        var total = _captures.Count();
        CountText = total > 0 ? $"· {total} 条" : "";

        var items = _captures.List(limit: 8);
        RecentItems.Clear();
        foreach (var item in items)
        {
            RecentItems.Add(new OverlayCaptureRowVm(item));
        }

        IsEmpty = RecentItems.Count == 0;
    }

    public bool SaveCapture(string rawText, CaptureSource source = CaptureSource.Overlay, string? sourceRef = null)
    {
        var text = rawText.Trim();
        if (text.Length == 0)
        {
            return false;
        }

        _captures.Add(text, source, sourceRef);
        _events.Publish(new DataChangedEvent("captures"));
        Refresh();
        HintRequested?.Invoke("已保存", false, false);
        return true;
    }

    public async Task SaveDroppedFilesAsync(IReadOnlyList<(string Name, string Path)> files)
    {
        if (files.Count == 0)
        {
            return;
        }

        if (_attachments is null)
        {
            HintRequested?.Invoke("附件库未就绪", true, false);
            return;
        }

        var savedCount = 0;
        var skipped = 0;
        string? lastError = null;
        foreach (var (_, path) in files)
        {
            if (string.IsNullOrWhiteSpace(path) || Directory.Exists(path) || !File.Exists(path))
            {
                skipped++;
                continue;
            }

            try
            {
                var saved = await _attachments.SaveLibraryFileAsync(path);
                _captures.Add("", CaptureSource.Drop, saved.StoredPath, null, saved.FileName, saved.MediaType);
                savedCount++;
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "悬浮窗保存拖入文件失败：{Path}", path);
                lastError = ex.Message;
            }
        }

        if (savedCount > 0)
        {
            _events.Publish(new DataChangedEvent("captures"));
            Refresh();
            var hint = skipped > 0
                ? $"已保存 {savedCount} 个文件（跳过 {skipped} 项）"
                : $"已保存 {savedCount} 个文件";
            HintRequested?.Invoke(hint, lastError is not null, false);
        }
        else if (lastError is not null)
        {
            HintRequested?.Invoke("保存失败", true, false);
        }
        else if (skipped > 0)
        {
            HintRequested?.Invoke("仅支持拖入文件", true, false);
        }
    }

    public void Copy(OverlayCaptureRowVm row)
    {
        try
        {
            var content = !string.IsNullOrWhiteSpace(row.Item.Text)
                ? row.Item.Text
                : (row.Item.AttachmentPath ?? row.AttachmentName);
            _clipboard.WriteText(content);
            HintRequested?.Invoke("已复制", false, false);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "复制速记内容失败。");
            HintRequested?.Invoke("复制失败", true, false);
        }
    }

    public void ConvertToTodo(OverlayCaptureRowVm row)
    {
        if (_todos is null) return;
        var sourceTitle = row.Text.Split('\n', 2)[0].Trim();
        var title = sourceTitle.Length > 48 ? sourceTitle[..48] : (sourceTitle.Length > 0 ? sourceTitle : "未命名速记");
        var details = string.IsNullOrWhiteSpace(row.Item.Text) ? null : row.Item.Text;
        var todo = _todos.Add(
            title,
            details,
            null,
            row.Item.Tags,
            null,
            row.Item.AttachmentPath,
            row.Item.AttachmentName,
            row.Item.MediaType);
        _captures.Delete(row.Id);
        _lastUndo = (row.Item, todo.Id);
        _events.Publish(new DataChangedEvent("todos"));
        _events.Publish(new DataChangedEvent("captures"));
        Refresh();
        HintRequested?.Invoke("已转为待办", false, true);
    }

    public void UndoLastConvert()
    {
        if (_todos is null || _lastUndo is not { } undo) return;
        _todos.Delete(undo.CreatedTodoId);
        _captures.Restore(undo.DeletedCapture);
        _lastUndo = null;
        _events.Publish(new DataChangedEvent("todos"));
        _events.Publish(new DataChangedEvent("captures"));
        Refresh();
        HintRequested?.Invoke("已撤销转换", false, false);
    }

    public void Delete(OverlayCaptureRowVm row)
    {
        _captures.Delete(row.Id);
        _events.Publish(new DataChangedEvent("captures"));
        Refresh();
        HintRequested?.Invoke("已删除", false, false);
    }

    private void OnDataChanged(DataChangedEvent ev)
    {
        if (ev.Kind == "captures")
        {
            _dispatcher.TryEnqueue(Refresh);
        }
    }
}
