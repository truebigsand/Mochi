using System.Collections.ObjectModel;
using System.IO.Enumeration;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using Mochi.App.Abstractions;
using Mochi.App.Common;
using Mochi.Core.Security;
using IOFileAttributes = System.IO.FileAttributes;

namespace Mochi.App.Features.Work;

public sealed partial class FilesPanelViewModel(
    IUiDispatcher dispatcher,
    ILogger<FilesPanelViewModel>? logger = null) : ViewModelBase
{
    private static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "bin", "obj", "node_modules", ".vs",
    };

    private string _root = "";
    private List<string> _allFiles = [];
    private bool? _lastRootExists;
    private string? _lastScanError;
    private CancellationTokenSource? _scanCts;
    private CancellationTokenSource? _previewCts;

    [ObservableProperty]
    private string _filterQuery = "";

    [ObservableProperty]
    private string _statusMessage = "";

    [ObservableProperty]
    private bool _hasStatus;

    [ObservableProperty]
    private bool _isPreviewOpen;

    [ObservableProperty]
    private string _previewTitle = "";

    [ObservableProperty]
    private string _previewText = "";

    public ObservableCollection<string> FilteredFiles { get; } = [];

    public void SetRoot(string rootPath)
    {
        if (!string.Equals(_root, rootPath, StringComparison.OrdinalIgnoreCase))
        {
            ClosePreview();
            PreviewTitle = "";
            PreviewText = "";
        }

        _root = rootPath;
        StartScan();
    }

    public void CancelPending()
    {
        CancelAndDispose(ref _scanCts);
        CancelAndDispose(ref _previewCts);
    }

    public void StartScan()
    {
        CancelAndDispose(ref _scanCts);
        var cts = new CancellationTokenSource();
        _scanCts = cts;
        var token = cts.Token;
        var root = _root;

        FilteredFiles.Clear();
        StatusMessage = "正在扫描工作区…";
        HasStatus = true;

        _ = Task.Run(() =>
        {
            var found = new List<string>();
            var exists = false;
            string? error = null;

            try
            {
                exists = !string.IsNullOrWhiteSpace(root) && Directory.Exists(root);
                if (exists)
                {
                    var options = new EnumerationOptions
                    {
                        RecurseSubdirectories = true,
                        IgnoreInaccessible = true,
                        AttributesToSkip = IOFileAttributes.ReparsePoint,
                    };
                    var enumerable = new FileSystemEnumerable<string>(
                        root,
                        (ref FileSystemEntry entry) => Path.GetRelativePath(root, entry.ToFullPath()).Replace('\\', '/'),
                        options)
                    {
                        ShouldIncludePredicate = (ref FileSystemEntry entry) => !entry.IsDirectory,
                        ShouldRecursePredicate = (ref FileSystemEntry entry) =>
                            (entry.Attributes & IOFileAttributes.ReparsePoint) == 0
                            && !SkipDirs.Contains(entry.FileName.ToString()),
                    };

                    foreach (var rel in enumerable)
                    {
                        if (token.IsCancellationRequested) return;
                        found.Add(rel);
                        if (found.Count >= 5000) break;
                    }

                    found.Sort(StringComparer.OrdinalIgnoreCase);
                }
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "扫描工作区目录失败：{Root}", root);
                error = $"扫描目录失败：{ex.Message}";
            }

            if (token.IsCancellationRequested) return;
            dispatcher.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested) return;
                _allFiles = found;
                _lastRootExists = exists;
                _lastScanError = error;
                ApplyFilter(exists, error);
            });
        }, token);
    }

    public void ApplyFilter(bool? rootExists = null, string? scanError = null)
    {
        var effectiveExists = rootExists ?? _lastRootExists;
        var effectiveError = scanError ?? _lastScanError;
        var query = FilterQuery.Trim();
        var filtered = query.Length == 0
            ? _allFiles
            : _allFiles.Where(f => f.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

        FilteredFiles.Clear();
        foreach (var rel in filtered.Take(200))
        {
            FilteredFiles.Add(rel);
        }

        if (!string.IsNullOrEmpty(effectiveError))
        {
            StatusMessage = effectiveError;
            HasStatus = true;
        }
        else if (effectiveExists == false)
        {
            StatusMessage = "工作区目录尚不存在：" + _root;
            HasStatus = true;
        }
        else if (FilteredFiles.Count == 0)
        {
            StatusMessage = "没有匹配的文件。";
            HasStatus = true;
        }
        else
        {
            StatusMessage = "";
            HasStatus = false;
        }
    }

    public void PreviewFile(string relative)
    {
        CancelAndDispose(ref _previewCts);
        var cts = new CancellationTokenSource();
        _previewCts = cts;
        var token = cts.Token;
        var root = _root;

        PreviewTitle = relative;
        PreviewText = "正在读取…";
        IsPreviewOpen = true;

        _ = Task.Run(() =>
        {
            string title = relative;
            string body;
            try
            {
                var fullRoot = Path.GetFullPath(root);
                var full = Path.GetFullPath(Path.Combine(fullRoot, relative));
                if (!PathGuard.IsWithin(full, fullRoot))
                {
                    body = "已拒绝：路径超出工作区根目录。";
                }
                else if (!File.Exists(full))
                {
                    body = "文件不存在或已被移除。";
                }
                else
                {
                    var attrs = File.GetAttributes(full);
                    if ((attrs & IOFileAttributes.ReparsePoint) != 0)
                    {
                        body = "已跳过符号链接或重解析点文件。";
                    }
                    else
                    {
                        var info = new FileInfo(full);
                        if (info.Length > 256_000)
                        {
                            body = $"文件较大（{AppUtilities.FormatBytes(info.Length)}），请通过对话工具分段查看。";
                        }
                        else
                        {
                            var probe = new byte[Math.Min(4096, (int)info.Length)];
                            using (var fs = File.OpenRead(full))
                            {
                                var read = fs.Read(probe, 0, probe.Length);
                                if (Array.IndexOf(probe, (byte)0, 0, read) >= 0)
                                {
                                    body = "检测到二进制文件，暂不支持文本预览。";
                                }
                                else
                                {
                                    fs.Position = 0;
                                    using var reader = new StreamReader(fs, detectEncodingFromByteOrderMarks: true);
                                    var content = reader.ReadToEnd();
                                    body = content.Length > 6000 ? content[..6000] + "\n…（已截断）" : content;
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "预览工作区文件失败：{File}", relative);
                body = "无法读取：" + ex.Message;
            }

            if (token.IsCancellationRequested) return;
            dispatcher.TryEnqueue(() =>
            {
                if (token.IsCancellationRequested) return;
                PreviewTitle = title;
                PreviewText = body;
                IsPreviewOpen = true;
            });
        }, token);
    }

    public void ClosePreview()
    {
        CancelAndDispose(ref _previewCts);
        IsPreviewOpen = false;
    }

    public override void Dispose()
    {
        CancelPending();
        base.Dispose();
    }

    private static void CancelAndDispose(ref CancellationTokenSource? slot)
    {
        var previous = Interlocked.Exchange(ref slot, null);
        if (previous is not null)
        {
            previous.Cancel();
            previous.Dispose();
        }
    }
}
