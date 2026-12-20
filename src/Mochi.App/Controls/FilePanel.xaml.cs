using System.Diagnostics;
using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;

namespace Mochi.App.Controls;

public sealed partial class FilePanel : UserControl
{
    private sealed record FileNode(string Name, string Path, bool IsDirectory)
    {
        public override string ToString() => Name;
    }

    private string? _root;
    private string? _selectedPath;
    private bool _selectedIsDirectory;

    public FilePanel()
    {
        InitializeComponent();
    }

    public void SetWorkspace(string? root)
    {
        _root = string.IsNullOrWhiteSpace(root) ? null : root;
        SetRootText(_root is null ? "未选择工作区" : DisplayRoot(_root), _root ?? "未选择工作区");
        if (FilterBox.Text.Length > 0)
        {
            FilterBox.Text = "";
        }

        Reload();
    }

    private void SetRootText(string text, string tip)
    {
        RootText.Text = text;
        ToolTipService.SetToolTip(RootText, tip);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(RootText, tip);
    }

    private void Reload()
    {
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

        var name = Path.GetFileName(_root);
        var rootNode = new TreeViewNode
        {
            Content = new FileNode(string.IsNullOrEmpty(name) ? _root : name, _root, true),
        };
        Tree.RootNodes.Add(rootNode);
        var query = FilterBox.Text.Trim();
        if (query.Length > 0)
        {
            LoadFiltered(rootNode, _root, query);
        }
        else
        {
            LoadChildren(rootNode, _root);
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

    private void LoadFiltered(TreeViewNode node, string root, string query)
    {
        node.Children.Clear();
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
                MaxRecursionDepth = 12,
            };
            foreach (var file in Directory.EnumerateFiles(root, "*", options))
            {
                scanned++;
                if (scanned > 40000)
                {
                    scanLimit = true;
                    break;
                }

                if (Path.GetFileName(file).Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    matches.Add(file);
                    if (matches.Count >= 300)
                    {
                        hitLimit = true;
                        break;
                    }
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            node.Children.Add(new TreeViewNode { Content = new FileNode("（无法读取）", root, false) });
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
            node.Children.Add(new TreeViewNode { Content = new FileNode("（无匹配文件）", root, true) });
        }

        var notes = new List<string>();
        if (hitLimit)
        {
            notes.Add("仅显示前 300 项匹配");
        }

        if (scanLimit)
        {
            notes.Add("扫描到 40000 项后停止，结果可能不完整");
        }

        FilterNote.Text = notes.Count > 0 ? string.Join("；", notes) + "。" : "";
        FilterNote.Visibility = notes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        node.HasUnrealizedChildren = false;
    }

    private void FilterBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_root is not null)
        {
            Reload();
        }
    }

    private void LoadChildren(TreeViewNode node, string path)
    {
        node.Children.Clear();
        try
        {
            var directories = Directory.EnumerateDirectories(path)
                .OrderBy(directory => Path.GetFileName(directory), StringComparer.OrdinalIgnoreCase)
                .Take(300);
            foreach (var directory in directories)
            {
                node.Children.Add(new TreeViewNode
                {
                    Content = new FileNode(Path.GetFileName(directory), directory, true),
                    HasUnrealizedChildren = true,
                });
            }

            var files = Directory.EnumerateFiles(path)
                .OrderBy(file => Path.GetFileName(file), StringComparer.OrdinalIgnoreCase)
                .Take(300);
            foreach (var file in files)
            {
                node.Children.Add(new TreeViewNode { Content = new FileNode(Path.GetFileName(file), file, false) });
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            node.Children.Add(new TreeViewNode { Content = new FileNode("（无法读取）", path, false) });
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
        if (file is null)
        {
            return;
        }

        _selectedPath = file.Path;
        _selectedIsDirectory = file.IsDirectory;
        if (file.IsDirectory)
        {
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
        try
        {
            ClearPreview();
            var info = new FileInfo(path);
            PreviewName.Text = $"{info.Name} · {FormatSize(info.Length)}";
            PreviewBox.Visibility = Visibility.Visible;
            if (info.Length > 2_000_000)
            {
                ShowNote("文件较大，未预览。");
                return;
            }

            var extension = info.Extension.ToLowerInvariant();
            if (extension is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".webp")
            {
                var storageFile = await StorageFile.GetFileFromPathAsync(path);
                using var stream = await storageFile.OpenAsync(FileAccessMode.Read);
                var bitmap = new BitmapImage();
                await bitmap.SetSourceAsync(stream);
                PreviewImage.Source = bitmap;
                PreviewImage.Visibility = Visibility.Visible;
                return;
            }

            var bytes = await File.ReadAllBytesAsync(path);
            if (Array.IndexOf(bytes, (byte)0) >= 0)
            {
                ShowNote("二进制文件，无法以文本方式预览。");
                return;
            }

            var text = Encoding.UTF8.GetString(bytes);
            if (text.Length > 6000)
            {
                text = text[..6000] + "\n…（已截断）";
            }

            PreviewText.Text = text;
            PreviewText.Visibility = Visibility.Visible;
        }
        catch (Exception exception)
        {
            ShowNote("预览失败：" + exception.Message);
            PreviewBox.Visibility = Visibility.Visible;
        }
    }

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

    private void Refresh_Click(object sender, RoutedEventArgs e) => Reload();

    private void Explorer_Click(object sender, RoutedEventArgs e)
    {
        if (_root is null || !Directory.Exists(_root))
        {
            return;
        }

        try
        {
            var target = _selectedPath ?? _root;
            var arguments = _selectedPath is not null && !_selectedIsDirectory ? $"/select,\"{target}\"" : $"\"{target}\"";
            Process.Start(new ProcessStartInfo("explorer.exe", arguments) { UseShellExecute = true });
        }
        catch (Exception exception) when (exception is IOException or System.ComponentModel.Win32Exception)
        {
        }
    }
}