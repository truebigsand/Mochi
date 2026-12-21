using CommunityToolkit.Mvvm.ComponentModel;
using Mochi.App.Abstractions;
using Mochi.App.Common;
using Mochi.Core.Storage;
using Mochi.Core.Storage.Repositories;

namespace Mochi.App.Features.Settings.Pages;

public sealed partial class DataPageViewModel(
    string dataRoot,
    Database database,
    ConversationRepository conversations,
    CaptureRepository captures,
    NoteRepository notes,
    TodoRepository todos,
    AttachmentStore attachments,
    IDialogService dialogs) : ViewModelBase
{
    [ObservableProperty]
    private string _statsText = "正在统计…";

    [ObservableProperty]
    private string _statusMessage = "";

    [ObservableProperty]
    private bool _statusIsError;

    [ObservableProperty]
    private bool _isBusy;

    public string DataRoot => dataRoot;
    public string DatabasePath => AppPaths.DatabasePath(dataRoot);

    public async Task RefreshStatsAsync()
    {
        try
        {
            var summary = await Task.Run(() =>
            {
                var dbPath = AppPaths.DatabasePath(dataRoot);
                var dbBytes = File.Exists(dbPath) ? new FileInfo(dbPath).Length : 0;
                var allConvs = conversations.List();
                var convCount = allConvs.Count;
                var msgCount = conversations.CountAllMessages();
                var captureCount = captures.Count();
                var noteCount = notes.Count();
                var todoCount = todos.Count();
                var (orphanDirs, orphanDirBytes) = attachments.CountOrphanDirectories(allConvs.Select(c => c.Id));
                var referencedLib = ListReferencedLibraryPaths();
                var (orphanLibFiles, orphanLibBytes) = attachments.CountOrphanLibraryFiles(referencedLib);
                var totalOrphans = orphanDirs + orphanLibFiles;
                var totalBytes = orphanDirBytes + orphanLibBytes;
                return $"数据库大小：{AppUtilities.FormatBytes(dbBytes)}\n"
                     + $"对话：{convCount} · 消息：{msgCount}\n"
                     + $"速记：{captureCount} · 笔记：{noteCount} · 待办：{todoCount}\n"
                     + $"孤儿附件：{totalOrphans} 项（目录 {orphanDirs} / 共享文件 {orphanLibFiles}，{AppUtilities.FormatBytes(totalBytes)}）";
            });
            StatsText = summary;
        }
        catch (Exception ex)
        {
            StatsText = "统计失败：" + ex.Message;
            SetStatus("读取统计信息失败：" + ex.Message, isError: true);
        }
    }

    public async Task BackupAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var target = await dialogs.PickSaveFileAsync($"mochi-backup-{DateTime.Now:yyyyMMdd-HHmm}.db", "SQLite 数据库", ".db");
            if (target is null) return;

            SetStatus("正在导出数据库备份…", isError: false);
            await Task.Run(() => database.BackupTo(target));
            SetStatus("已备份到：" + target, isError: false);
        }
        catch (Exception ex)
        {
            SetStatus("备份失败：" + ex.Message, isError: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task CleanupOrphansAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var confirmed = await dialogs.ConfirmAsync("清理孤儿附件", "将永久删除不属于任何现有对话、速记、笔记或待办的附件，确定继续吗？", "清理", "取消", danger: true);
            if (!confirmed)
            {
                return;
            }

            SetStatus("正在清理孤儿附件…", isError: false);
            var (removedDirs, removedFiles, freedBytes) = await Task.Run(() =>
            {
                var validIds = conversations.List().Select(c => c.Id).ToList();
                var dirRes = attachments.CleanupOrphanDirectories(validIds);
                var libRes = attachments.CleanupOrphanLibraryFiles(ListReferencedLibraryPaths());
                return (dirRes.RemovedDirectories, libRes.RemovedFiles, dirRes.FreedBytes + libRes.FreedBytes);
            });
            SetStatus(
                removedDirs == 0 && removedFiles == 0
                    ? "没有需要清理的孤儿附件。"
                    : $"已清理 {removedDirs} 个目录与 {removedFiles} 个共享文件，释放 {AppUtilities.FormatBytes(freedBytes)}。",
                isError: false);
            await RefreshStatsAsync();
        }
        catch (Exception ex)
        {
            SetStatus("清理失败：" + ex.Message, isError: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private List<string> ListReferencedLibraryPaths()
    {
        var list = new List<string>();
        list.AddRange(captures.ListReferencedAttachmentPaths());
        list.AddRange(notes.ListReferencedAttachmentPaths());
        list.AddRange(todos.ListReferencedAttachmentPaths());
        return list;
    }

    private void SetStatus(string text, bool isError)
    {
        StatusMessage = text;
        StatusIsError = isError;
    }
}
