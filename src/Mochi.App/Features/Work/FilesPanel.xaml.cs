using System.IO.Enumeration;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Mochi.App.Services;
using IOFileAttributes = System.IO.FileAttributes;

namespace Mochi.App.Features.Work;

public sealed partial class FilesPanel : UserControl
{
    private static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "bin", "obj", "node_modules", ".vs",
    };

    private readonly AppHost _host;
    private string _root = "";
    private List<string> _allFiles = [];
    private CancellationTokenSource? _scanCts;
    private DispatcherTimer? _filterTimer;

    public FilesPanel(AppHost host)
    {
        _host = host;
        InitializeComponent();
    }

    public void SetRoot(string rootPath)
    {
        _root = rootPath;
        StartScan();
    }

    private void StartScan()
    {
        _scanCts?.Cancel();
        _scanCts?.Dispose();
        _scanCts = new CancellationTokenSource();
        var token = _scanCts.Token;
        var root = _root;

        FilesListPanel.Children.Clear();
        FilesListPanel.Children.Add(new TextBlock
        {
            Text = "正在扫描工作区…",
            FontSize = 12,
            Foreground = _host.Theme.Brush("MochiTextMutedBrush"),
            Margin = new Thickness(6, 10, 0, 0),
        });

        _ = Task.Run(() =>
        {
            var found = new List<string>();
            if (Directory.Exists(root))
            {
                try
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
                        if (token.IsCancellationRequested) break;
                        found.Add(rel);
                        if (found.Count >= 400) break;
                    }
                }
                catch (Exception)
                {
                }
            }

            if (token.IsCancellationRequested) return;
            found.Sort(StringComparer.OrdinalIgnoreCase);
            DispatcherQueue.TryEnqueue(() =>
            {
                _allFiles = found;
                RenderList();
            });
        }, token);
    }

    private void RenderList()
    {
        FilesListPanel.Children.Clear();
        var query = FilterBox.Text.Trim();
        var filtered = query.Length == 0
            ? _allFiles
            : _allFiles.Where(f => f.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

        if (!Directory.Exists(_root))
        {
            FilesListPanel.Children.Add(new TextBlock
            {
                Text = "工作区目录尚不存在：" + _root,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = _host.Theme.Brush("MochiTextMutedBrush"),
                Margin = new Thickness(6, 10, 0, 0),
            });
            return;
        }

        if (filtered.Count == 0)
        {
            FilesListPanel.Children.Add(new TextBlock
            {
                Text = "没有匹配的文件。",
                FontSize = 12,
                Foreground = _host.Theme.Brush("MochiTextMutedBrush"),
                Margin = new Thickness(6, 10, 0, 0),
            });
            return;
        }

        foreach (var rel in filtered.Take(200))
        {
            var captured = rel;
            var btn = new Button
            {
                Content = captured,
                FontFamily = Application.Current.Resources["MochiMonoFontFamily"] as FontFamily ?? new FontFamily("Consolas"),
                FontSize = 11.5,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(8, 4, 8, 4),
                Foreground = _host.Theme.Brush("MochiTextSecondaryBrush"),
            };
            btn.Click += (_, _) => PreviewFile(captured);
            FilesListPanel.Children.Add(btn);
        }
    }

    private void PreviewFile(string relative)
    {
        try
        {
            var full = Path.Combine(_root, relative);
            if (!File.Exists(full)) return;
            var info = new FileInfo(full);
            if (info.Length > 256_000)
            {
                PreviewTitle.Text = relative;
                PreviewText.Text = $"文件较大（{AppUtilities.FormatBytes(info.Length)}），请通过对话工具分段查看。";
            }
            else
            {
                var content = File.ReadAllText(full);
                PreviewTitle.Text = relative;
                PreviewText.Text = content.Length > 6000 ? content[..6000] + "\n…（已截断）" : content;
            }

            PreviewBorder.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            PreviewTitle.Text = relative;
            PreviewText.Text = "无法读取：" + ex.Message;
            PreviewBorder.Visibility = Visibility.Visible;
        }
    }

    private void OnFilterChanged(object sender, TextChangedEventArgs e)
    {
        _filterTimer?.Stop();
        _filterTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _filterTimer.Tick -= OnFilterTick;
        _filterTimer.Tick += OnFilterTick;
        _filterTimer.Start();
    }

    private void OnFilterTick(object? sender, object e)
    {
        _filterTimer?.Stop();
        RenderList();
    }

    private void OnRefreshClicked(object sender, RoutedEventArgs e) => StartScan();
    private void OnClosePreviewClicked(object sender, RoutedEventArgs e) => PreviewBorder.Visibility = Visibility.Collapsed;
}
