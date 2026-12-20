using System.Diagnostics;
using System.IO.Enumeration;
using System.Text;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Mochi.App.Services;
using Windows.Storage;

namespace Mochi.App.Features.Work;

public sealed partial class FilePanel : UserControl
{
    private const int MaxMatches = 300;
    private const int MaxScanEntries = 40_000;
    private const int MaxPreviewBytes = 64 * 1024;
    private const int MaxPreviewChars = 6000;
    private static readonly HashSet<string> SkippedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "node_modules", "bin", "obj",
    };

    private sealed record FileNode(string Name, string Path, bool IsDirectory, bool IsPlaceholder = false)
    {
        public override string ToString() => Name;
    }

    private readonly DispatcherQueueTimer? _filterTimer;
    private CancellationTokenSource? _filterCts;
    private int _previewVersion;
    private bool _suppressFilterReload;
    private string? _root;
    private string? _selectedPath;
    private bool _selectedIsDirectory;

    public FilePanel()
    {
        InitializeComponent();
        _filterTimer = DispatcherQueue?.CreateTimer();
        if (_filterTimer is not null)
        {
            _filterTimer.Interval = TimeSpan.FromMilliseconds(180);
            _filterTimer.IsRepeating = false;
            _filterTimer.Tick += (_, _) => _ = ReloadAsync();
        }
    }

    public void SetWorkspace(string? root)
    {
        _root = string.IsNullOrWhiteSpace(root) ? null : root;
        SetRootText(_root is null ? "未选择工作区" : DisplayRoot(_root), _root ?? "未选择工作区");
        if (FilterBox.Text.Length > 0)
        {
            _suppressFilterReload = true;
            FilterBox.Text = "";
            _suppressFilterReload = false;
        }

        _filterTimer?.Stop();
        _ = ReloadAsync();
    }

    private void SetRootText(string text, string tip)
    {
        RootText.Text = text;
        ToolTipService.SetToolTip(RootText, tip);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(RootText, tip);
    }

    private async Task ReloadAsync()
    {
        _filterCts?.Cancel();
        _filterCts?.Dispose();
        _filterCts = null;

        _previewVersion++;
        Tree.RootNodes.Clear();
        EmptyState.Visibility = Visibility.Collapsed;
        FilterNote.Text = "";
        FilterNote.Visibility = Visibility.Collapsed;
        ClearPreview();
        _selectedPath = null;

        if (_root is null || !Directory.Exists(_root))
        {
            if (_root is not null)
            {
                SetRootText(DisplayRoot(_root) + "（目录不存在）", _root + "（目录不存在）");
                ShowEmptyState("工作区目录不存在");
            }
            else
            {
                ShowEmptyState("选择一个工作区后查看文件");
            }

            return;
        }

        var root = _root;
        var label = DisplayRoot(root);
        SetRootText(label, root);
        var rootNode = new TreeViewNode
        {
            Content = new FileNode(label, root, true),
        };
        Tree.RootNodes.Add(rootNode);

        var query = FilterBox.Text.Trim();
        if (query.Length > 0)
        {
            var cts = new CancellationTokenSource();
            _filterCts = cts;
            await LoadFilteredAsync(rootNode, root, query, cts.Token);
        }
        else
        {
            LoadChildren(rootNode, root);
        }

        if (_root != root)
        {
            return;
        }

        rootNode.IsExpanded = true;
        if (query.Length == 0 && rootNode.Children.Count == 0)
        {
            ShowEmptyState("这个工作区还没有文件。");
        }
    }

    private static string DisplayRoot(string root)
    {
        var trimmed = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = Path.GetFileName(trimmed);
        return string.IsNullOrEmpty(name) ? root : name;
    }

    private void ShowEmptyState(string message)
    {
        EmptyText.Text = message;
        EmptyState.Visibility = Visibility.Visible;
    }

    private async Task LoadFilteredAsync(TreeViewNode node, string root, string query, CancellationToken cancellationToken)
    {
        List<string> matches;
        bool hitLimit;
        bool scanLimit;
        bool failed;
        try
        {
            (matches, hitLimit, scanLimit, failed) = await Task.Run(() => ScanFiles(root, query, cancellationToken), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (cancellationToken.IsCancellationRequested || _root != root)
        {
            return;
        }

        node.Children.Clear();
        if (failed)
        {
            node.Children.Add(new TreeViewNode { Content = new FileNode("（无法读取）", root, false, IsPlaceholder: true) });
            node.HasUnrealizedChildren = false;
            return;
        }

        foreach (var file in matches.OrderBy(file => Path.GetRelativePath(root, file), StringComparer.OrdinalIgnoreCase))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            node.Children.Add(new TreeViewNode { Content = new FileNode(relative, file, false) });
        }

        if (matches.Count == 0)
        {
            node.Children.Add(new TreeViewNode { Content = new FileNode("（无匹配文件）", root, false, IsPlaceholder: true) });
        }

        var notes = new List<string>();
        if (hitLimit)
        {
            notes.Add($"仅显示前 {MaxMatches} 项匹配");
        }

        if (scanLimit)
        {
            notes.Add($"扫描到 {MaxScanEntries} 项后停止，结果可能不完整");
        }

        FilterNote.Text = notes.Count > 0 ? string.Join("；", notes) + "。" : "";
        FilterNote.Visibility = notes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        node.HasUnrealizedChildren = false;
    }

    private static (List<string> Matches, bool HitLimit, bool ScanLimit, bool Failed) ScanFiles(string root, string query, CancellationToken cancellationToken)
    {
        var matches = new List<string>();
        var scanned = 0;
        var hitLimit = false;
        var scanLimit = false;
        try
        {
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = System.IO.FileAttributes.ReparsePoint,
                MaxRecursionDepth = 12,
            };
            var enumerable = new FileSystemEnumerable<string>(
                root,
                (ref FileSystemEntry entry) => entry.ToFullPath(),
                options)
            {
                ShouldIncludePredicate = (ref FileSystemEntry entry) => !entry.IsDirectory,
                ShouldRecursePredicate = (ref FileSystemEntry entry) =>
                    (entry.Attributes & System.IO.FileAttributes.ReparsePoint) == 0
                    && !SkippedDirectories.Contains(entry.FileName.ToString()),
            };
            foreach (var file in enumerable)
            {
                cancellationToken.ThrowIfCancellationRequested();
                scanned++;
                if (scanned > MaxScanEntries)
                {
                    scanLimit = true;
                    break;
                }

                if (Path.GetFileName(file).Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    matches.Add(file);
                    if (matches.Count >= MaxMatches)
                    {
                        hitLimit = true;
                        break;
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return ([], false, false, true);
        }

        return (matches, hitLimit, scanLimit, false);
    }

    private void FilterBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressFilterReload || _root is null)
        {
            return;
        }

        if (_filterTimer is null)
        {
            _ = ReloadAsync();
        }
        else
        {
            _filterTimer.Stop();
            _filterTimer.Start();
        }
    }

    private void LoadChildren(TreeViewNode node, string path)
    {
        node.Children.Clear();
        try
        {
            var directories = Directory.EnumerateDirectories(path)
                .OrderBy(directory => Path.GetFileName(directory), StringComparer.OrdinalIgnoreCase)
                .ToList();
            foreach (var directory in directories.Take(MaxMatches))
            {
                node.Children.Add(new TreeViewNode
                {
                    Content = new FileNode(Path.GetFileName(directory), directory, true),
                    HasUnrealizedChildren = true,
                });
            }

            var files = Directory.EnumerateFiles(path)
                .OrderBy(file => Path.GetFileName(file), StringComparer.OrdinalIgnoreCase)
                .ToList();
            foreach (var file in files.Take(MaxMatches))
            {
                node.Children.Add(new TreeViewNode { Content = new FileNode(Path.GetFileName(file), file, false) });
            }

            if (directories.Count > MaxMatches || files.Count > MaxMatches)
            {
                node.Children.Add(new TreeViewNode { Content = new FileNode("（更多条目未显示）", path, false, IsPlaceholder: true) });
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            node.Children.Add(new TreeViewNode { Content = new FileNode("（无法读取）", path, false, IsPlaceholder: true) });
        }

        node.HasUnrealizedChildren = false;
    }

    private void Tree_Expanding(TreeView sender, TreeViewExpandingEventArgs args)
    {
        if (args.Node.HasUnrealizedChildren && args.Node.Content is FileNode { IsDirectory: true } directory)
        {
            LoadChildren(args.Node, directory.Path);
        }
    }

    private async void Tree_ItemInvoked(TreeView sender, TreeViewItemInvokedEventArgs args)
    {
        var file = args.InvokedItem switch
        {
            FileNode node => node,
            TreeViewNode { Content: FileNode node } => node,
            _ => null,
        };
        if (file is null || file.IsPlaceholder)
        {
            return;
        }

        _selectedPath = file.Path;
        _selectedIsDirectory = file.IsDirectory;
        if (file.IsDirectory)
        {
            _previewVersion++;
            ClearPreview();
            return;
        }

        await PreviewAsync(file.Path);
    }

    private void ClearPreview()
    {
        PreviewBox.Visibility = Visibility.Collapsed;
        PreviewName.Text = "";
        PreviewText.Text = "";
        PreviewText.Visibility = Visibility.Collapsed;
        PreviewImage.Source = null;
        PreviewImage.Visibility = Visibility.Collapsed;
        PreviewNote.Text = "";
        PreviewNote.Visibility = Visibility.Collapsed;
    }

    private async Task PreviewAsync(string path)
    {
        var version = ++_previewVersion;
        try
        {
            ClearPreview();
            var info = new FileInfo(path);
            PreviewName.Text = $"{info.Name} · {FormatSize(info.Length)}";
            PreviewBox.Visibility = Visibility.Visible;

            var extension = info.Extension.ToLowerInvariant();
            if (extension is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".webp")
            {
                if (info.Length > 10_000_000)
                {
                    ShowNote("图片较大，未预览。");
                    return;
                }

                var storageFile = await StorageFile.GetFileFromPathAsync(path);
                if (version != _previewVersion) return;
                using var stream = await storageFile.OpenAsync(FileAccessMode.Read);
                if (version != _previewVersion) return;
                var bitmap = new BitmapImage();
                await bitmap.SetSourceAsync(stream);
                if (version != _previewVersion) return;
                PreviewImage.Source = bitmap;
                PreviewImage.Visibility = Visibility.Visible;
                return;
            }

            var (text, isBinary, truncated) = await Task.Run(() => ReadPreviewText(path));
            if (version != _previewVersion) return;
            if (isBinary)
            {
                ShowNote("二进制文件，无法以文本方式预览。");
                return;
            }

            PreviewText.Text = truncated ? text + "\n…（已截断）" : text;
            PreviewText.Visibility = Visibility.Visible;
        }
        catch (Exception exception)
        {
            if (version != _previewVersion) return;
            ShowNote("预览失败：" + exception.Message);
            PreviewBox.Visibility = Visibility.Visible;
        }
    }

    private static (string Text, bool IsBinary, bool Truncated) ReadPreviewText(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var buffer = new byte[MaxPreviewBytes];
        var read = stream.Read(buffer, 0, buffer.Length);
        var moreAvailable = stream.Position < stream.Length;
        if (!HasUnicodeBom(buffer, read) && Array.IndexOf(buffer, (byte)0, 0, read) >= 0)
        {
            return ("", true, false);
        }

        string text;
        if (read >= 2 && buffer[0] == 0xFF && buffer[1] == 0xFE)
        {
            text = Encoding.Unicode.GetString(buffer, 2, read - 2);
        }
        else if (read >= 2 && buffer[0] == 0xFE && buffer[1] == 0xFF)
        {
            text = Encoding.BigEndianUnicode.GetString(buffer, 2, read - 2);
        }
        else if (read >= 3 && buffer[0] == 0xEF && buffer[1] == 0xBB && buffer[2] == 0xBF)
        {
            text = Encoding.UTF8.GetString(buffer, 3, read - 3);
        }
        else
        {
            text = Encoding.UTF8.GetString(buffer, 0, read);
        }

        var truncated = moreAvailable;
        if (text.Length > MaxPreviewChars)
        {
            var cut = MaxPreviewChars;
            if (char.IsHighSurrogate(text[cut - 1]))
            {
                cut--;
            }

            text = text[..cut];
            truncated = true;
        }

        return (text, false, truncated);
    }

    private static bool HasUnicodeBom(byte[] buffer, int length)
        => (length >= 2 && ((buffer[0] == 0xFF && buffer[1] == 0xFE) || (buffer[0] == 0xFE && buffer[1] == 0xFF)))
           || (length >= 4 && ((buffer[0] == 0xFF && buffer[1] == 0xFE && buffer[2] == 0x00 && buffer[3] == 0x00)
                               || (buffer[0] == 0x00 && buffer[1] == 0x00 && buffer[2] == 0xFE && buffer[3] == 0xFF)));

    private void ShowNote(string message)
    {
        PreviewNote.Text = message;
        PreviewNote.Visibility = Visibility.Visible;
    }

    private static string FormatSize(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} B";
        }

        if (bytes < 1024 * 1024)
        {
            return $"{bytes / 1024.0:0.#} KB";
        }

        return $"{bytes / 1024.0 / 1024.0:0.#} MB";
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => _ = ReloadAsync();

    private void Explorer_Click(object sender, RoutedEventArgs e)
    {
        if (_root is null || !Directory.Exists(_root))
        {
            return;
        }

        try
        {
            var target = _selectedPath ?? _root;
            if (_selectedPath is not null && !_selectedIsDirectory)
            {
                var start = new ProcessStartInfo("explorer.exe") { UseShellExecute = true };
                start.ArgumentList.Add("/select," + target);
                Process.Start(start);
            }
            else
            {
                AppHelpers.OpenFolderInExplorer(target);
            }
        }
        catch (Exception)
        {
        }
    }
}
