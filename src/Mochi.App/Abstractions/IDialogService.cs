namespace Mochi.App.Abstractions;

public interface IDialogService
{
    Task<bool> ConfirmAsync(string title, string content, string primaryText = "确定", string closeText = "取消", bool danger = false);
    Task AlertAsync(string title, string content);
    Task<string?> ShowRenameAsync(string title, string currentValue, string placeholder = "请输入新名称");
    Task<string?> PickFolderAsync();
    Task<IReadOnlyList<string>> PickFilesAsync(params string[] extensions);
    Task<string?> PickSaveFileAsync(string suggestedName, string fileTypeLabel, string extension);
}
