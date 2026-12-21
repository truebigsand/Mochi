using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using Mochi.App.Abstractions;
using Mochi.App.Common;
using Mochi.Core.Domain;
using Mochi.Core.Storage.Repositories;
using Mochi.Core.Tools;

namespace Mochi.App.Features.Overlay;

public sealed class OverlayCaptureRowVm(CaptureItem item)
{
    public CaptureItem Item { get; } = item;
    public string Id => Item.Id;
    public string Text => Item.Text;
    public string MetaText => $"{AppUtilities.CaptureSourceLabel(Item.Source)} · {AppUtilities.FormatRelativeTime(Item.CreatedAt)}";
}

public sealed partial class OverlayCaptureViewModel : ViewModelBase
{
    private readonly CaptureRepository _captures;
    private readonly AppEventBus _events;
    private readonly IClipboardService _clipboard;
    private readonly IUiDispatcher _dispatcher;
    private readonly ILogger<OverlayCaptureViewModel>? _logger;

    [ObservableProperty]
    private string _countText = "";

    [ObservableProperty]
    private bool _isEmpty = true;

    public OverlayCaptureViewModel(
        CaptureRepository captures,
        AppEventBus events,
        IClipboardService clipboard,
        IUiDispatcher dispatcher,
        ILogger<OverlayCaptureViewModel>? logger = null)
    {
        _captures = captures;
        _events = events;
        _clipboard = clipboard;
        _dispatcher = dispatcher;
        _logger = logger;
        Track(_events.Subscribe<DataChangedEvent>(OnDataChanged));
    }

    public event Action<string, bool>? HintRequested;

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
        HintRequested?.Invoke("已保存", false);
        return true;
    }

    public void SaveDroppedFiles(IReadOnlyList<(string Name, string Path)> files)
    {
        if (files.Count == 0)
        {
            return;
        }

        foreach (var (name, path) in files)
        {
            _captures.Add($"拖入文件：{name}", CaptureSource.Drop, path);
        }

        _events.Publish(new DataChangedEvent("captures"));
        Refresh();
        HintRequested?.Invoke($"已保存 {files.Count} 个文件", false);
    }

    public void Copy(OverlayCaptureRowVm row)
    {
        try
        {
            _clipboard.WriteText(row.Text);
            HintRequested?.Invoke("已复制", false);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "复制速记内容失败。");
            HintRequested?.Invoke("复制失败", true);
        }
    }

    public void Delete(OverlayCaptureRowVm row)
    {
        _captures.Delete(row.Id);
        _events.Publish(new DataChangedEvent("captures"));
        Refresh();
        HintRequested?.Invoke("已删除", false);
    }

    private void OnDataChanged(DataChangedEvent ev)
    {
        if (ev.Kind == "captures")
        {
            _dispatcher.TryEnqueue(Refresh);
        }
    }
}
